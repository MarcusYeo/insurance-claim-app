using Chubb.Claims.Api.Auth;
using Chubb.Claims.Api.Common;
using Chubb.Claims.Api.Data;
using Chubb.Claims.Api.Domain;
using Chubb.Claims.Api.Dtos;
using Chubb.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Chubb.Claims.Api.Services;

public sealed class ClaimService(
    ClaimsDbContext db,
    IOptions<ExchangeRateOptions> exchangeRates,
    IOptions<StorageOptions> storageOptions,
    IOptions<AuthorizationOptions> authorizationOptions,
    IHostEnvironment environment,
    TimeProvider timeProvider)
{
    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pdf", ".jpg", ".jpeg", ".png", ".webp", ".doc", ".docx", ".txt"
    };

    private readonly ExchangeRateOptions _fx = exchangeRates.Value;
    private readonly StorageOptions _storage = storageOptions.Value;
    private readonly AuthorizationOptions _authorization = authorizationOptions.Value;

    private DateTimeOffset Now => timeProvider.GetUtcNow();
    private DateOnly Today => DateOnly.FromDateTime(Now.UtcDateTime);

    // ---------------------------------------------------------------------
    // Customer profile, policies and dashboard
    // ---------------------------------------------------------------------

    public async Task<CustomerProfileDto> GetCustomerProfileAsync(ActorContext actor, CancellationToken ct)
    {
        var customer = await LoadActorCustomerAsync(actor, ct);
        var activePolicies = customer.Policies.Count(p => p.CoversIncidentOn(Today));
        return new CustomerProfileDto
        {
            Id = customer.Id,
            UserId = customer.UserId,
            FullName = customer.FullName,
            Email = customer.Email,
            Phone = customer.Phone,
            Market = customer.Market,
            MemberSince = customer.CreatedAt,
            ActivePolicies = activePolicies,
            TotalPolicies = customer.Policies.Count
        };
    }

    public async Task<List<PolicyDto>> GetMyPoliciesAsync(ActorContext actor, string? type, CancellationToken ct)
    {
        var customer = await LoadActorCustomerAsync(actor, ct);
        var typeFilter = ParseOptionalEnum<PolicyType>(type, "type");
        var policies = customer.Policies.AsEnumerable();
        if (typeFilter.HasValue)
        {
            policies = policies.Where(p => p.PolicyType == typeFilter.Value);
        }

        return policies
            .OrderByDescending(p => p.CoversIncidentOn(Today))
            .ThenBy(p => p.EndDate)
            .Select(p => ClaimMapper.ToPolicyDto(p, _fx, Today, p.Claims.Count))
            .ToList();
    }

    public async Task<CustomerDashboardDto> GetCustomerDashboardAsync(ActorContext actor, CancellationToken ct)
    {
        var customer = await LoadActorCustomerAsync(actor, ct);
        var claims = await db.Claims.AsNoTracking()
            .Include(c => c.Policy)
            .Where(c => c.CustomerId == customer.Id)
            .OrderByDescending(c => c.UpdatedAt).ThenByDescending(c => c.ClaimNumber)
            .ToListAsync(ct);

        return new CustomerDashboardDto
        {
            ActivePolicies = customer.Policies.Count(p => p.CoversIncidentOn(Today)),
            TotalSubmittedClaims = claims.Count,
            UnderAssessmentClaims = claims.Count(c => c.Status.IsUnderAssessment()),
            PendingInformationClaims = claims.Count(c => c.Status == ClaimStatus.PENDING_INFORMATION),
            ApprovedClaims = claims.Count(c => c.Status is ClaimStatus.APPROVED or ClaimStatus.SETTLEMENT or ClaimStatus.PAID or ClaimStatus.SETTLED),
            RejectedClaims = claims.Count(c => c.Status == ClaimStatus.REJECTED),
            SettledClaims = claims.Count(c => c.Status == ClaimStatus.SETTLED),
            RecentClaims = claims.Take(5).Select(c => ClaimMapper.ToCustomerSummary(c, _fx)).ToList()
        };
    }

    public async Task<PagedResult<CustomerClaimSummaryDto>> GetMyClaimsAsync(
        ActorContext actor, string? status, int page, int pageSize, CancellationToken ct)
    {
        EnsureCustomerActor(actor);
        var statusFilter = ParseOptionalEnum<ClaimStatus>(status, "status");
        var query = db.Claims.AsNoTracking().Include(c => c.Policy).Where(c => c.CustomerId == actor.CustomerId);
        if (statusFilter.HasValue)
        {
            query = query.Where(c => c.Status == statusFilter.Value);
        }

        var (normalizedPage, normalizedSize, skip) = Paging.Normalize(page, pageSize);
        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(c => c.UpdatedAt).ThenByDescending(c => c.CreatedAt)
            .ThenByDescending(c => c.ClaimNumber)
            .Skip(skip).Take(normalizedSize).ToListAsync(ct);

        return new PagedResult<CustomerClaimSummaryDto>
        {
            Items = items.Select(c => ClaimMapper.ToCustomerSummary(c, _fx)).ToList(),
            Page = normalizedPage,
            PageSize = normalizedSize,
            TotalCount = total
        };
    }

    // ---------------------------------------------------------------------
    // Claim submission and customer actions
    // ---------------------------------------------------------------------

    public async Task<CustomerClaimDetailDto> SubmitClaimAsync(ActorContext actor, SubmitClaimRequest request, CancellationToken ct)
    {
        EnsureCustomerActor(actor);
        var now = Now;
        var today = Today;

        var policy = await db.Policies.Include(p => p.Customer)
            .FirstOrDefaultAsync(p => p.Id == request.PolicyId && p.CustomerId == actor.CustomerId, ct);
        if (policy is null)
        {
            throw new ApiException(StatusCodes.Status404NotFound, "Policy not found or does not belong to you.");
        }

        if (!policy.IsActive || !policy.CoversIncidentOn(today))
        {
            throw new ApiException(StatusCodes.Status400BadRequest,
                "The selected policy is not active today and cannot be used for a new claim.");
        }

        if (request.IncidentDate > today)
        {
            throw new ApiException(StatusCodes.Status400BadRequest, "The incident date cannot be in the future.");
        }

        if (request.IncidentDate < policy.StartDate || request.IncidentDate > policy.EndDate)
        {
            throw new ApiException(StatusCodes.Status400BadRequest,
                $"The incident date must fall within the policy coverage period ({policy.StartDate:yyyy-MM-dd} to {policy.EndDate:yyyy-MM-dd}).");
        }

        if (!string.Equals(request.ClaimType.ToString(), policy.PolicyType.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            throw new ApiException(StatusCodes.Status400BadRequest,
                $"Claim type {request.ClaimType} does not match the selected policy type {policy.PolicyType}.");
        }

        var description = (request.Description ?? string.Empty).Trim();
        if (description.Length is < 10 or > 4000)
        {
            throw new ApiException(StatusCodes.Status400BadRequest, "Description must be between 10 and 4000 characters.");
        }

        if (request.ClaimedAmount <= 0)
        {
            throw new ApiException(StatusCodes.Status400BadRequest, "Claimed amount must be greater than zero.");
        }

        if (!HasAtMostTwoDecimals(request.ClaimedAmount))
        {
            throw new ApiException(StatusCodes.Status400BadRequest, "Claimed amount cannot have more than two decimal places.");
        }

        if (request.ClaimedAmount > policy.CoverageLimit)
        {
            throw new ApiException(StatusCodes.Status400BadRequest,
                $"Claimed amount cannot exceed the policy coverage limit of {policy.CoverageLimit:N2} {policy.Currency}.");
        }

        var claimedMyr = MoneyConverter.ToReporting(request.ClaimedAmount, policy.Currency, _fx);
        var priority = claimedMyr >= 100_000m ? ClaimPriority.CRITICAL
            : claimedMyr >= ClaimStatusRules.HighValueThresholdMyr ? ClaimPriority.HIGH
            : ClaimPriority.MEDIUM;

        var claim = new Claim
        {
            Id = Guid.NewGuid(),
            ClaimNumber = ($"CLM-{now:yyyy}-{Guid.NewGuid():N}")[..17].ToUpperInvariant(),
            CustomerId = actor.CustomerId!.Value,
            PolicyId = policy.Id,
            ClaimType = request.ClaimType,
            Market = policy.Market,
            Currency = policy.Currency,
            IncidentDate = request.IncidentDate,
            Description = description,
            ClaimedAmount = request.ClaimedAmount,
            Priority = priority,
            Status = ClaimStatus.NEW,
            CreatedAt = now,
            UpdatedAt = now,
            Version = 1
        };

        db.Claims.Add(claim);
        db.ClaimActivities.AddRange(
            NewActivity(claim, null, ClaimStatus.SUBMITTED, "Claim submitted",
                $"Claim {claim.ClaimNumber} submitted against policy {policy.PolicyNumber}.", actor, now),
            NewActivity(claim, ClaimStatus.SUBMITTED, ClaimStatus.NEW, "Queued for triage",
                "Claim entered the incoming claims queue for assignment.", actor, now.AddTicks(1)));
        db.OutboxEvents.Add(OutboxFactory.Create(claim, ClaimEventTypes.ClaimSubmitted, now));

        await db.SaveChangesAsync(ct);
        return await GetCustomerClaimDetailInternalAsync(claim.Id, ct);
    }

    public async Task<DocumentDto> UploadDocumentAsync(
        ActorContext actor, Guid claimId, IFormFile? file, string? documentType, CancellationToken ct)
    {
        var claim = await db.Claims.Include(c => c.Documents).FirstOrDefaultAsync(c => c.Id == claimId, ct)
                    ?? throw new ApiException(StatusCodes.Status404NotFound, "Claim not found.");
        AuthorizeDocumentAccess(actor, claim, forWrite: true);

        if (file is null || file.Length == 0)
        {
            throw new ApiException(StatusCodes.Status400BadRequest, "A non-empty file is required.");
        }

        if (file.Length > _storage.MaxFileSizeBytes)
        {
            throw new ApiException(StatusCodes.Status400BadRequest,
                $"File exceeds the maximum allowed size of {_storage.MaxFileSizeBytes / (1024 * 1024)} MB.");
        }

        var originalName = Path.GetFileName(file.FileName).Trim();
        if (string.IsNullOrWhiteSpace(originalName) || originalName.Length > 260)
        {
            throw new ApiException(StatusCodes.Status400BadRequest, "A valid file name (up to 260 characters) is required.");
        }

        var extension = Path.GetExtension(originalName);
        if (!AllowedExtensions.Contains(extension))
        {
            throw new ApiException(StatusCodes.Status400BadRequest,
                $"File type '{extension}' is not allowed. Allowed types: {string.Join(", ", AllowedExtensions.OrderBy(x => x))}.");
        }

        var now = Now;
        var root = ResolveStorageRoot();
        var claimDirectory = Path.Combine(root, claim.Id.ToString("N"));
        Directory.CreateDirectory(claimDirectory);
        var storedName = $"{Guid.NewGuid():N}{extension.ToLowerInvariant()}";
        var fullPath = Path.Combine(claimDirectory, storedName);

        await using (var stream = new FileStream(fullPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            await file.CopyToAsync(stream, ct);
        }

        var normalizedType = string.IsNullOrWhiteSpace(documentType) ? "Supporting document" : documentType.Trim();
        if (normalizedType.Length > 80)
        {
            normalizedType = normalizedType[..80];
        }

        var document = new ClaimDocument
        {
            Id = Guid.NewGuid(),
            ClaimId = claim.Id,
            FileName = originalName,
            StoredName = storedName,
            ContentType = string.IsNullOrWhiteSpace(file.ContentType) ? "application/octet-stream" : file.ContentType,
            FileSize = file.Length,
            DocumentType = normalizedType,
            UploadedByUserId = actor.UserId,
            UploadedByName = actor.FullName,
            UploadedAt = now
        };
        db.ClaimDocuments.Add(document);
        db.ClaimActivities.Add(NewActivity(claim, claim.Status, claim.Status, "Document uploaded",
            $"{normalizedType}: {originalName}", actor, now));
        claim.UpdatedAt = now;
        await db.SaveChangesAsync(ct);

        return ClaimMapper.ToDocumentDto(document);
    }

    public async Task<(Stream Stream, string ContentType, string FileName)> DownloadDocumentAsync(
        ActorContext actor, Guid claimId, Guid documentId, CancellationToken ct)
    {
        var claim = await db.Claims.AsNoTracking().Include(c => c.Documents)
            .FirstOrDefaultAsync(c => c.Id == claimId, ct)
            ?? throw new ApiException(StatusCodes.Status404NotFound, "Claim not found.");
        AuthorizeDocumentAccess(actor, claim, forWrite: false);

        var document = claim.Documents.FirstOrDefault(d => d.Id == documentId)
                       ?? throw new ApiException(StatusCodes.Status404NotFound, "Document not found.");
        var fullPath = Path.Combine(ResolveStorageRoot(), claim.Id.ToString("N"), document.StoredName);
        if (!File.Exists(fullPath))
        {
            throw new ApiException(StatusCodes.Status404NotFound, "Document content is no longer available.");
        }

        var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        await Task.CompletedTask;
        return (stream, document.ContentType, document.FileName);
    }

    public async Task<CustomerClaimDetailDto> RespondToInformationAsync(
        ActorContext actor, Guid claimId, AdditionalInformationRequest request, CancellationToken ct)
    {
        EnsureCustomerActor(actor);
        var claim = await LoadClaimForUpdateAsync(claimId, ct);
        if (claim.CustomerId != actor.CustomerId)
        {
            throw new ApiException(StatusCodes.Status404NotFound, "Claim not found.");
        }

        if (claim.Status != ClaimStatus.PENDING_INFORMATION)
        {
            throw new ApiException(StatusCodes.Status409Conflict,
                "This claim is not currently awaiting additional information.");
        }

        var message = (request.Message ?? string.Empty).Trim();
        if (message.Length is < 2 or > 4000)
        {
            throw new ApiException(StatusCodes.Status400BadRequest, "Response message must be between 2 and 4000 characters.");
        }

        var now = Now;
        var previous = claim.Status;
        claim.CustomerResponseMessage = message;
        claim.CustomerRespondedAt = now;
        claim.Status = ClaimStatus.CUSTOMER_RESPONDS;
        claim.UpdatedAt = now;
        db.ClaimActivities.Add(NewActivity(claim, previous, ClaimStatus.CUSTOMER_RESPONDS,
            "Customer responded to information request", message, actor, now));
        await db.SaveChangesAsync(ct);

        return ClaimMapper.ToCustomerDetail(await LoadClaimDetailReadAsync(claimId, ct), _fx);
    }

    // ---------------------------------------------------------------------
    // Claim reads
    // ---------------------------------------------------------------------

    public async Task<object> GetClaimAsync(ActorContext actor, Guid claimId, CancellationToken ct)
    {
        var claim = await LoadClaimDetailReadAsync(claimId, ct);

        if (actor.Role == UserRole.CUSTOMER)
        {
            if (claim.CustomerId != actor.CustomerId)
            {
                throw new ApiException(StatusCodes.Status404NotFound, "Claim not found.");
            }

            return ClaimMapper.ToCustomerDetail(claim, _fx);
        }

        if (actor.Role == UserRole.CLAIMS_OFFICER)
        {
            AuthorizeOfficerClaimAccess(actor, claim);
        }

        return ClaimMapper.ToStaffDetail(claim, _fx, Now);
    }

    public async Task<PagedResult<ClaimSummaryDto>> GetQueueAsync(
        ActorContext actor, string? claimType, string? market, string? priority, string? search,
        DateOnly? dateFrom, DateOnly? dateTo, int page, int pageSize, CancellationToken ct)
    {
        var now = Now;
        var query = db.Claims.AsNoTracking()
            .Include(c => c.Customer).Include(c => c.Policy).Include(c => c.AssignedOfficer)
            .Where(c => c.AssignedOfficerId == null && c.Status == ClaimStatus.NEW);
        query = ApplyCommonFilters(query, claimType, market, priority, search, dateFrom, dateTo);

        var (normalizedPage, normalizedSize, skip) = Paging.Normalize(page, pageSize);
        var total = await query.CountAsync(ct);
        var items = await query.OrderBy(c => c.CreatedAt).ThenBy(c => c.ClaimNumber)
            .Skip(skip).Take(normalizedSize).ToListAsync(ct);

        return new PagedResult<ClaimSummaryDto>
        {
            Items = items.Select(c => ClaimMapper.ToStaffSummary(c, _fx, now)).ToList(),
            Page = normalizedPage,
            PageSize = normalizedSize,
            TotalCount = total
        };
    }

    public async Task<PagedResult<ClaimSummaryDto>> GetAssignedAsync(
        ActorContext actor, string? status, string? claimType, string? market, string? priority,
        string? search, bool? overdue, DateOnly? dateFrom, DateOnly? dateTo, int page, int pageSize,
        CancellationToken ct)
    {
        if (actor.Role != UserRole.CLAIMS_OFFICER || actor.OfficerId is null)
        {
            throw new ApiException(StatusCodes.Status403Forbidden, "Only claims officers can access their assigned claims.");
        }

        var now = Now;
        var statusFilter = ParseOptionalEnum<ClaimStatus>(status, "status");
        var query = db.Claims.AsNoTracking()
            .Include(c => c.Customer).Include(c => c.Policy).Include(c => c.AssignedOfficer)
            .Where(c => c.AssignedOfficerId == actor.OfficerId);
        if (statusFilter.HasValue)
        {
            query = query.Where(c => c.Status == statusFilter.Value);
        }

        query = ApplyCommonFilters(query, claimType, market, priority, search, dateFrom, dateTo);
        if (overdue == true)
        {
            var cutoff = now.AddDays(-ClaimStatusRules.OverdueAfterDays);
            query = query.Where(c => c.Status != ClaimStatus.REJECTED && c.Status != ClaimStatus.SETTLED && c.CreatedAt < cutoff);
        }

        var (normalizedPage, normalizedSize, skip) = Paging.Normalize(page, pageSize);
        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(c => c.UpdatedAt).ThenByDescending(c => c.CreatedAt)
            .ThenByDescending(c => c.ClaimNumber)
            .Skip(skip).Take(normalizedSize).ToListAsync(ct);

        return new PagedResult<ClaimSummaryDto>
        {
            Items = items.Select(c => ClaimMapper.ToStaffSummary(c, _fx, now)).ToList(),
            Page = normalizedPage,
            PageSize = normalizedSize,
            TotalCount = total
        };
    }

    public async Task<OfficerDashboardDto> GetOfficerDashboardAsync(ActorContext actor, CancellationToken ct)
    {
        if (actor.Role != UserRole.CLAIMS_OFFICER || actor.OfficerId is null)
        {
            throw new ApiException(StatusCodes.Status403Forbidden, "Only claims officers have an officer dashboard.");
        }

        var officerId = actor.OfficerId.Value;
        var officer = await db.Officers.AsNoTracking().FirstOrDefaultAsync(o => o.Id == officerId, ct)
                      ?? throw new ApiException(StatusCodes.Status404NotFound, "Officer profile not found.");
        var now = Now;
        var active = await db.Claims.AsNoTracking()
            .Where(c => c.AssignedOfficerId == officerId && c.Status != ClaimStatus.REJECTED && c.Status != ClaimStatus.SETTLED)
            .Select(c => new { c.Status, c.ClaimedAmount, c.Currency, c.CreatedAt })
            .ToListAsync(ct);
        var newInQueue = await db.Claims.AsNoTracking()
            .CountAsync(c => c.AssignedOfficerId == null && c.Status == ClaimStatus.NEW, ct);

        return new OfficerDashboardDto
        {
            TotalAssignedClaims = active.Count,
            NewClaimsInQueue = newInQueue,
            UnderAssessmentClaims = active.Count(c => c.Status.IsUnderAssessment()),
            PendingDocumentsClaims = active.Count(c => c.Status == ClaimStatus.PENDING_INFORMATION),
            PendingApprovalClaims = active.Count(c => c.Status == ClaimStatus.PENDING_APPROVAL),
            OverdueClaims = active.Count(c => (now - c.CreatedAt).TotalDays > ClaimStatusRules.OverdueAfterDays),
            HighValueClaims = active.Count(c => MoneyConverter.ToReporting(c.ClaimedAmount, c.Currency, _fx) >= ClaimStatusRules.HighValueThresholdMyr),
            ApprovalLimitMyr = officer.ApprovalLimitMyr
        };
    }

    // ---------------------------------------------------------------------
    // Officer and manager workflow operations
    // ---------------------------------------------------------------------

    public async Task<ClaimDetailDto> PickupClaimAsync(ActorContext actor, Guid claimId, CancellationToken ct)
    {
        if (actor.Role != UserRole.CLAIMS_OFFICER || actor.OfficerId is null)
        {
            throw new ApiException(StatusCodes.Status403Forbidden, "Only claims officers can pick up incoming claims.");
        }

        var officerId = actor.OfficerId.Value;
        var now = Now;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var affected = await db.Claims
            .Where(c => c.Id == claimId && c.AssignedOfficerId == null && c.Status == ClaimStatus.NEW)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(c => c.AssignedOfficerId, officerId)
                .SetProperty(c => c.Status, ClaimStatus.ASSIGNED)
                .SetProperty(c => c.AssignedAt, now)
                .SetProperty(c => c.UpdatedAt, now), ct);

        if (affected == 0)
        {
            var exists = await db.Claims.AsNoTracking().AnyAsync(c => c.Id == claimId, ct);
            throw new ApiException(exists ? StatusCodes.Status409Conflict : StatusCodes.Status404NotFound,
                exists ? "Claim is no longer available in the incoming queue." : "Claim not found.");
        }

        var claim = await db.Claims.FirstAsync(c => c.Id == claimId, ct);
        db.ClaimActivities.Add(NewActivity(claim, ClaimStatus.NEW, ClaimStatus.ASSIGNED,
            "Claim picked up", $"Picked up from the incoming queue by {actor.FullName}.", actor, now));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return await GetStaffClaimDetailInternalAsync(claimId, ct);
    }

    public async Task<ClaimDetailDto> AssignClaimAsync(ActorContext actor, Guid claimId, AssignClaimRequest request, CancellationToken ct)
    {
        if (actor.Role != UserRole.CLAIMS_MANAGER)
        {
            throw new ApiException(StatusCodes.Status403Forbidden, "Only claims managers can assign or reassign claims.");
        }

        var claim = await LoadClaimForUpdateAsync(claimId, ct);
        if (claim.Status.IsTerminal())
        {
            throw new ApiException(StatusCodes.Status409Conflict, "Closed claims cannot be assigned or reassigned.");
        }

        var officer = await db.Officers.FirstOrDefaultAsync(o => o.Id == request.OfficerId && o.IsActive, ct)
                      ?? throw new ApiException(StatusCodes.Status400BadRequest, "The selected claims officer does not exist or is inactive.");
        if (claim.AssignedOfficerId == officer.Id)
        {
            throw new ApiException(StatusCodes.Status409Conflict, $"Claim is already assigned to {officer.FullName}.");
        }

        var now = Now;
        var previousStatus = claim.Status;
        var previousOfficerName = claim.AssignedOfficer?.FullName;
        var newStatus = previousStatus is ClaimStatus.NEW or ClaimStatus.SUBMITTED ? ClaimStatus.ASSIGNED : previousStatus;

        claim.AssignedOfficerId = officer.Id;
        claim.AssignedAt ??= now;
        claim.Status = newStatus;
        claim.UpdatedAt = now;

        var notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();
        if (notes is { Length: > 1000 })
        {
            throw new ApiException(StatusCodes.Status400BadRequest, "Assignment notes cannot exceed 1000 characters.");
        }

        var action = previousOfficerName is null ? "Claim assigned" : "Claim reassigned";
        var description = previousOfficerName is null
            ? $"Assigned to {officer.FullName} by {actor.FullName}."
            : $"Reassigned from {previousOfficerName} to {officer.FullName} by {actor.FullName}.";
        if (notes is not null)
        {
            description += $" Notes: {notes}";
        }

        db.ClaimActivities.Add(NewActivity(claim, previousStatus, newStatus, action, description, actor, now));
        await db.SaveChangesAsync(ct);
        return await GetStaffClaimDetailInternalAsync(claimId, ct);
    }

    public async Task<ClaimDetailDto> AssessClaimAsync(ActorContext actor, Guid claimId, AssessClaimRequest request, CancellationToken ct)
    {
        var claim = await LoadClaimForUpdateAsync(claimId, ct);
        AuthorizeWorkflowAccess(actor, claim);

        if (claim.Status == ClaimStatus.NEW || claim.Status == ClaimStatus.ASSIGNED)
        {
            if (claim.AssignedOfficerId is null)
            {
                throw new ApiException(StatusCodes.Status409Conflict, "Claim must be picked up or assigned before assessment.");
            }
        }

        if (claim.Status is ClaimStatus.PENDING_INFORMATION)
        {
            throw new ApiException(StatusCodes.Status409Conflict, "Claim is awaiting a customer response and cannot be assessed yet.");
        }

        if (claim.Status is ClaimStatus.APPROVED or ClaimStatus.REJECTED or ClaimStatus.SETTLEMENT or ClaimStatus.PAID or ClaimStatus.SETTLED)
        {
            throw new ApiException(StatusCodes.Status409Conflict, $"Claim cannot be assessed in status {claim.Status}.");
        }

        var notes = (request.AssessmentNotes ?? string.Empty).Trim();
        if (notes.Length is < 5 or > 4000)
        {
            throw new ApiException(StatusCodes.Status400BadRequest, "Assessment notes must be between 5 and 4000 characters.");
        }

        if (request.RecommendedAmount is < 0)
        {
            throw new ApiException(StatusCodes.Status400BadRequest, "Recommended amount cannot be negative.");
        }

        if (request.RecommendedAmount.HasValue && !HasAtMostTwoDecimals(request.RecommendedAmount.Value))
        {
            throw new ApiException(StatusCodes.Status400BadRequest, "Recommended amount cannot have more than two decimal places.");
        }

        if (request.RecommendedAmount.HasValue && request.RecommendedAmount.Value > claim.ClaimedAmount)
        {
            throw new ApiException(StatusCodes.Status400BadRequest, "Recommended amount cannot exceed the claimed amount.");
        }

        var recommended = request.RecommendedAmount ??
                          claim.Assessments.OrderByDescending(a => a.CreatedAt).FirstOrDefault()?.RecommendedAmount;
        if (request.SubmitForApproval && (recommended is null || recommended <= 0))
        {
            throw new ApiException(StatusCodes.Status400BadRequest,
                "A recommended settlement amount is required before submitting the claim for approval.");
        }

        var now = Now;
        var previousStatus = claim.Status;
        var decision = request.SubmitForApproval ? "SubmittedForApproval" : "Assessment";
        db.ClaimAssessments.Add(new ClaimAssessment
        {
            Id = Guid.NewGuid(),
            ClaimId = claim.Id,
            AssessorUserId = actor.UserId,
            AssessorName = actor.FullName,
            AssessmentNotes = notes,
            RecommendedAmount = request.RecommendedAmount ?? recommended,
            Decision = decision,
            CreatedAt = now
        });

        if (request.SubmitForApproval)
        {
            if (previousStatus != ClaimStatus.PENDING_APPROVAL)
            {
                db.ClaimActivities.Add(NewActivity(claim, previousStatus, ClaimStatus.ASSESSED,
                    "Assessment completed", notes, actor, now));
                db.ClaimActivities.Add(NewActivity(claim, ClaimStatus.ASSESSED, ClaimStatus.PENDING_APPROVAL,
                    "Submitted for approval", $"Recommended amount: {recommended:N2} {claim.Currency}.", actor, now.AddTicks(1)));
            }
            else
            {
                db.ClaimActivities.Add(NewActivity(claim, previousStatus, ClaimStatus.PENDING_APPROVAL,
                    "Assessment updated", notes, actor, now));
            }

            claim.Status = ClaimStatus.PENDING_APPROVAL;
        }
        else
        {
            var next = previousStatus == ClaimStatus.PENDING_APPROVAL ? ClaimStatus.PENDING_APPROVAL : ClaimStatus.UNDER_ASSESSMENT;
            var action = previousStatus == ClaimStatus.ASSIGNED ? "Assessment started"
                : previousStatus == ClaimStatus.CUSTOMER_RESPONDS ? "Assessment resumed"
                : "Assessment updated";
            db.ClaimActivities.Add(NewActivity(claim, previousStatus, next, action, notes, actor, now));
            claim.Status = next;
        }

        claim.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        return await GetStaffClaimDetailInternalAsync(claimId, ct);
    }

    public async Task<ClaimDetailDto> RequestInformationAsync(
        ActorContext actor, Guid claimId, RequestInformationRequest request, CancellationToken ct)
    {
        if (actor.Role != UserRole.CLAIMS_OFFICER || actor.OfficerId is null)
        {
            throw new ApiException(StatusCodes.Status403Forbidden, "Only the assigned claims officer can request additional information.");
        }

        var claim = await LoadClaimForUpdateAsync(claimId, ct);
        if (claim.AssignedOfficerId != actor.OfficerId)
        {
            throw new ApiException(StatusCodes.Status403Forbidden, "Only the assigned claims officer can request additional information.");
        }

        if (claim.Status is not (ClaimStatus.ASSIGNED or ClaimStatus.UNDER_ASSESSMENT or ClaimStatus.CUSTOMER_RESPONDS or ClaimStatus.ASSESSED or ClaimStatus.PENDING_APPROVAL))
        {
            throw new ApiException(StatusCodes.Status409Conflict, $"Additional information cannot be requested in status {claim.Status}.");
        }

        var message = (request.Message ?? string.Empty).Trim();
        if (message.Length is < 5 or > 2000)
        {
            throw new ApiException(StatusCodes.Status400BadRequest, "Information request message must be between 5 and 2000 characters.");
        }

        var now = Now;
        var previousStatus = claim.Status;
        claim.InfoRequestMessage = message;
        claim.InfoRequestedAt = now;
        claim.CustomerResponseMessage = null;
        claim.CustomerRespondedAt = null;
        claim.Status = ClaimStatus.PENDING_INFORMATION;
        claim.UpdatedAt = now;

        db.ClaimAssessments.Add(new ClaimAssessment
        {
            Id = Guid.NewGuid(),
            ClaimId = claim.Id,
            AssessorUserId = actor.UserId,
            AssessorName = actor.FullName,
            AssessmentNotes = message,
            Decision = "InfoRequested",
            CreatedAt = now
        });
        db.ClaimActivities.Add(NewActivity(claim, previousStatus, ClaimStatus.PENDING_INFORMATION,
            "Additional information requested", message, actor, now));

        await db.SaveChangesAsync(ct);
        return await GetStaffClaimDetailInternalAsync(claimId, ct);
    }

    public async Task<ClaimDetailDto> UpdateReserveAsync(
        ActorContext actor, Guid claimId, UpdateReserveRequest request, CancellationToken ct)
    {
        var claim = await LoadClaimForUpdateAsync(claimId, ct);
        AuthorizeWorkflowAccess(actor, claim);

        if (claim.Status.IsTerminal() || claim.Status is ClaimStatus.APPROVED or ClaimStatus.SETTLEMENT or ClaimStatus.PAID)
        {
            throw new ApiException(StatusCodes.Status409Conflict, "Reserve cannot be changed after a claim has been decided.");
        }

        if (claim.TotalPaid > 0)
        {
            throw new ApiException(StatusCodes.Status409Conflict, "Reserve cannot be changed after payments have started.");
        }

        if (request.EstimatedReserve < 0)
        {
            throw new ApiException(StatusCodes.Status400BadRequest, "Estimated reserve cannot be negative.");
        }

        if (request.EstimatedReserve > claim.ClaimedAmount)
        {
            throw new ApiException(StatusCodes.Status400BadRequest, "Estimated reserve cannot exceed the claimed amount.");
        }

        if (!HasAtMostTwoDecimals(request.EstimatedReserve))
        {
            throw new ApiException(StatusCodes.Status400BadRequest, "Estimated reserve cannot have more than two decimal places.");
        }

        var reason = (request.Reason ?? string.Empty).Trim();
        if (reason.Length is < 3 or > 1000)
        {
            throw new ApiException(StatusCodes.Status400BadRequest, "Reserve reason must be between 3 and 1000 characters.");
        }

        if (request.EstimatedReserve == claim.EstimatedReserve)
        {
            throw new ApiException(StatusCodes.Status409Conflict, "New reserve is the same as the current reserve.");
        }

        var now = Now;
        var previousReserve = claim.EstimatedReserve;
        claim.EstimatedReserve = request.EstimatedReserve;
        claim.Version++;
        claim.UpdatedAt = now;

        db.ReserveHistory.Add(new ReserveHistory
        {
            Id = Guid.NewGuid(),
            ClaimId = claim.Id,
            PreviousReserve = previousReserve,
            NewReserve = request.EstimatedReserve,
            Reason = reason,
            ChangedByUserId = actor.UserId,
            ChangedByName = actor.FullName,
            ChangedAt = now
        });
        db.ClaimActivities.Add(NewActivity(claim, claim.Status, claim.Status, "Reserve updated",
            $"Reserve changed from {previousReserve:N2} to {request.EstimatedReserve:N2} {claim.Currency}. Reason: {reason}", actor, now));
        db.OutboxEvents.Add(OutboxFactory.Create(claim, ClaimEventTypes.ReserveChanged, now));

        await db.SaveChangesAsync(ct);
        return await GetStaffClaimDetailInternalAsync(claimId, ct);
    }

    public async Task<ClaimDetailDto> ApproveClaimAsync(
        ActorContext actor, Guid claimId, ApproveClaimRequest request, CancellationToken ct)
    {
        var claim = await LoadClaimForUpdateAsync(claimId, ct);
        AuthorizeWorkflowAccess(actor, claim);

        if (claim.Status is not (ClaimStatus.UNDER_ASSESSMENT or ClaimStatus.ASSESSED or ClaimStatus.PENDING_APPROVAL))
        {
            throw new ApiException(StatusCodes.Status409Conflict,
                $"Claim must be under assessment or pending approval before it can be approved. Current status: {claim.Status}.");
        }

        var latestRecommendation = claim.Assessments.OrderByDescending(a => a.CreatedAt)
            .FirstOrDefault(a => a.RecommendedAmount.HasValue)?.RecommendedAmount;
        if (latestRecommendation is null || latestRecommendation <= 0)
        {
            throw new ApiException(StatusCodes.Status400BadRequest,
                "A positive assessment recommendation is required before a claim can be approved.");
        }

        var recommendation = latestRecommendation.Value;
        var approvedAmount = request.ApprovedAmount ?? recommendation;
        if (approvedAmount <= 0)
        {
            throw new ApiException(StatusCodes.Status400BadRequest, "Approved amount must be greater than zero.");
        }

        if (!HasAtMostTwoDecimals(approvedAmount))
        {
            throw new ApiException(StatusCodes.Status400BadRequest, "Approved amount cannot have more than two decimal places.");
        }

        if (approvedAmount > claim.ClaimedAmount)
        {
            throw new ApiException(StatusCodes.Status400BadRequest, "Approved amount cannot exceed the claimed amount.");
        }

        var isOverride = approvedAmount > recommendation;
        var approvedAmountMyr = MoneyConverter.ToReporting(approvedAmount, claim.Currency, _fx);
        if (actor.Role == UserRole.CLAIMS_OFFICER)
        {
            if (isOverride)
            {
                throw new ApiException(StatusCodes.Status403Forbidden,
                    $"Approval amount of {approvedAmount:N2} {claim.Currency} exceeds the assessment recommendation of {recommendation:N2} {claim.Currency}. Escalate to a Claims Manager.");
            }

            var officer = await db.Officers.AsNoTracking().FirstOrDefaultAsync(o => o.Id == actor.OfficerId, ct)
                          ?? throw new ApiException(StatusCodes.Status403Forbidden, "Officer profile not found.");
            if (approvedAmountMyr > officer.ApprovalLimitMyr)
            {
                throw new ApiException(StatusCodes.Status403Forbidden,
                    $"Approval amount of {approvedAmountMyr:N2} MYR exceeds your delegated authority of {officer.ApprovalLimitMyr:N2} MYR. Escalate to a Claims Manager.");
            }
        }
        else if (actor.Role == UserRole.CLAIMS_MANAGER)
        {
            if (approvedAmountMyr > _authorization.ManagerApprovalLimitMyr)
            {
                throw new ApiException(StatusCodes.Status403Forbidden,
                    $"Approval amount of {approvedAmountMyr:N2} MYR exceeds the manager approval limit of {_authorization.ManagerApprovalLimitMyr:N2} MYR.");
            }
        }

        var justification = request.Notes?.Trim() ?? string.Empty;
        if (isOverride && justification.Length == 0)
        {
            throw new ApiException(StatusCodes.Status400BadRequest,
                "A justification is required when approving above the assessment recommendation.");
        }

        if (justification.Length > 2000)
        {
            throw new ApiException(StatusCodes.Status400BadRequest, "Approval notes cannot exceed 2000 characters.");
        }

        var auditNotes = isOverride
            ? $"Override above recommendation {recommendation:N2} {claim.Currency}. Justification: {justification}"
            : justification.Length == 0 ? $"Approved by {actor.FullName}." : justification;
        if (auditNotes.Length > 2000)
        {
            throw new ApiException(StatusCodes.Status400BadRequest, "Approval audit notes cannot exceed 2000 characters.");
        }

        var now = Now;
        var previousStatus = claim.Status;
        claim.ApprovedAmount = approvedAmount;
        claim.EstimatedReserve = approvedAmount;
        claim.Status = ClaimStatus.APPROVED;
        claim.ApprovedAt = now;
        claim.ApprovedByUserId = actor.UserId;
        claim.RejectionReason = null;
        claim.RejectedAt = null;
        claim.Version++;
        claim.UpdatedAt = now;

        db.ClaimAssessments.Add(new ClaimAssessment
        {
            Id = Guid.NewGuid(),
            ClaimId = claim.Id,
            AssessorUserId = actor.UserId,
            AssessorName = actor.FullName,
            AssessmentNotes = auditNotes,
            RecommendedAmount = approvedAmount,
            Decision = "Approved",
            CreatedAt = now
        });
        db.ClaimActivities.Add(NewActivity(claim, previousStatus, ClaimStatus.APPROVED, "Claim approved",
            $"Approved amount: {approvedAmount:N2} {claim.Currency} ({approvedAmountMyr:N2} MYR). {auditNotes}", actor, now));
        db.OutboxEvents.Add(OutboxFactory.Create(claim, ClaimEventTypes.ClaimApproved, now));

        await db.SaveChangesAsync(ct);
        return await GetStaffClaimDetailInternalAsync(claimId, ct);
    }

    public async Task<ClaimDetailDto> RejectClaimAsync(
        ActorContext actor, Guid claimId, RejectClaimRequest request, CancellationToken ct)
    {
        var claim = await LoadClaimForUpdateAsync(claimId, ct);
        AuthorizeWorkflowAccess(actor, claim);

        if (claim.Status is not (ClaimStatus.ASSIGNED or ClaimStatus.UNDER_ASSESSMENT or ClaimStatus.PENDING_INFORMATION
            or ClaimStatus.CUSTOMER_RESPONDS or ClaimStatus.ASSESSED or ClaimStatus.PENDING_APPROVAL))
        {
            throw new ApiException(StatusCodes.Status409Conflict, $"Claim cannot be rejected in status {claim.Status}.");
        }

        if (claim.TotalPaid > 0)
        {
            throw new ApiException(StatusCodes.Status409Conflict, "A claim with recorded payments cannot be rejected.");
        }

        var reason = (request.Reason ?? string.Empty).Trim();
        if (reason.Length is < 5 or > 2000)
        {
            throw new ApiException(StatusCodes.Status400BadRequest, "Rejection reason must be between 5 and 2000 characters.");
        }

        var now = Now;
        var previousStatus = claim.Status;
        claim.EstimatedReserve = 0m;
        claim.ApprovedAmount = 0m;
        claim.Status = ClaimStatus.REJECTED;
        claim.RejectedAt = now;
        claim.RejectionReason = reason;
        claim.Version++;
        claim.UpdatedAt = now;

        db.ClaimAssessments.Add(new ClaimAssessment
        {
            Id = Guid.NewGuid(),
            ClaimId = claim.Id,
            AssessorUserId = actor.UserId,
            AssessorName = actor.FullName,
            AssessmentNotes = reason,
            Decision = "Rejected",
            CreatedAt = now
        });
        db.ClaimActivities.Add(NewActivity(claim, previousStatus, ClaimStatus.REJECTED, "Claim rejected", reason, actor, now));
        db.OutboxEvents.Add(OutboxFactory.Create(claim, ClaimEventTypes.ClaimRejected, now));

        await db.SaveChangesAsync(ct);
        return await GetStaffClaimDetailInternalAsync(claimId, ct);
    }

    public async Task<ClaimDetailDto> BeginSettlementAsync(ActorContext actor, Guid claimId, CancellationToken ct)
    {
        var claim = await LoadClaimForUpdateAsync(claimId, ct);
        AuthorizeWorkflowAccess(actor, claim);
        if (claim.Status != ClaimStatus.APPROVED)
        {
            throw new ApiException(StatusCodes.Status409Conflict, "Only an approved claim can move into settlement.");
        }

        var now = Now;
        claim.Status = ClaimStatus.SETTLEMENT;
        claim.UpdatedAt = now;
        db.ClaimActivities.Add(NewActivity(claim, ClaimStatus.APPROVED, ClaimStatus.SETTLEMENT,
            "Settlement initiated", $"Settlement processing started by {actor.FullName}.", actor, now));
        await db.SaveChangesAsync(ct);
        return await GetStaffClaimDetailInternalAsync(claimId, ct);
    }

    public async Task<ClaimDetailDto> RecordPaymentAsync(
        ActorContext actor, Guid claimId, RecordPaymentRequest request, CancellationToken ct)
    {
        if (actor.Role != UserRole.CLAIMS_OFFICER || actor.OfficerId is null)
        {
            throw new ApiException(StatusCodes.Status403Forbidden, "Only the assigned claims officer can record settlement payments.");
        }

        var claim = await LoadClaimForUpdateAsync(claimId, ct);
        if (claim.AssignedOfficerId != actor.OfficerId)
        {
            throw new ApiException(StatusCodes.Status403Forbidden, "Only the assigned claims officer can record settlement payments.");
        }

        if (claim.Status is not (ClaimStatus.APPROVED or ClaimStatus.SETTLEMENT or ClaimStatus.PAID))
        {
            throw new ApiException(StatusCodes.Status409Conflict, $"Payments cannot be recorded in status {claim.Status}.");
        }

        var remaining = claim.EstimatedReserve - claim.TotalPaid;
        if (remaining <= 0)
        {
            throw new ApiException(StatusCodes.Status409Conflict, "This claim has no remaining balance to pay.");
        }

        if (request.Amount <= 0)
        {
            throw new ApiException(StatusCodes.Status400BadRequest, "Payment amount must be greater than zero.");
        }

        if (!HasAtMostTwoDecimals(request.Amount))
        {
            throw new ApiException(StatusCodes.Status400BadRequest, "Payment amount cannot have more than two decimal places.");
        }

        if (request.Amount > remaining)
        {
            throw new ApiException(StatusCodes.Status400BadRequest,
                $"Payment amount exceeds the remaining approved balance of {remaining:N2} {claim.Currency}.");
        }

        var reference = (request.PaymentReference ?? string.Empty).Trim();
        if (reference.Length is < 2 or > 80)
        {
            throw new ApiException(StatusCodes.Status400BadRequest, "Payment reference must be between 2 and 80 characters.");
        }

        if (await db.ClaimPayments.AnyAsync(p => p.PaymentReference == reference, ct))
        {
            throw new ApiException(StatusCodes.Status409Conflict, "A payment with this reference has already been recorded.");
        }

        var method = string.IsNullOrWhiteSpace(request.PaymentMethod) ? "Bank transfer" : request.PaymentMethod.Trim();
        if (method.Length > 60)
        {
            throw new ApiException(StatusCodes.Status400BadRequest, "Payment method cannot exceed 60 characters.");
        }

        var notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();
        if (notes is { Length: > 1000 })
        {
            throw new ApiException(StatusCodes.Status400BadRequest, "Payment notes cannot exceed 1000 characters.");
        }

        var now = Now;
        var timeline = now;
        if (claim.Status == ClaimStatus.APPROVED)
        {
            db.ClaimActivities.Add(NewActivity(claim, ClaimStatus.APPROVED, ClaimStatus.SETTLEMENT,
                "Settlement initiated", "Settlement started automatically when the first payment was recorded.", actor, timeline));
            timeline = timeline.AddTicks(1);
        }

        var previousForPayment = claim.Status == ClaimStatus.PAID ? ClaimStatus.PAID : ClaimStatus.SETTLEMENT;
        claim.TotalPaid += request.Amount;
        claim.Version++;
        claim.UpdatedAt = now;

        db.ClaimPayments.Add(new ClaimPayment
        {
            Id = Guid.NewGuid(),
            ClaimId = claim.Id,
            Amount = request.Amount,
            Currency = claim.Currency,
            PaymentReference = reference,
            PaymentMethod = method,
            Notes = notes,
            RecordedByUserId = actor.UserId,
            RecordedByName = actor.FullName,
            PaidAt = now,
            CreatedAt = now
        });

        var newRemaining = claim.EstimatedReserve - claim.TotalPaid;
        var paymentAction = previousForPayment == ClaimStatus.PAID ? "Additional payment recorded" : "Payment recorded";
        db.ClaimActivities.Add(NewActivity(claim, previousForPayment, ClaimStatus.PAID, paymentAction,
            $"Paid {request.Amount:N2} {claim.Currency} via {method}. Reference: {reference}. Remaining balance: {newRemaining:N2} {claim.Currency}.",
            actor, timeline));
        claim.Status = ClaimStatus.PAID;

        if (newRemaining <= 0)
        {
            // Persist the final PaymentMade snapshot before closing the claim so the outbox
            // sequences the vN payment event ahead of the vN+1 settlement event deterministically.
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            db.OutboxEvents.Add(OutboxFactory.Create(claim, ClaimEventTypes.PaymentMade, now, nameof(ClaimStatus.PAID)));
            await db.SaveChangesAsync(ct);

            claim.Status = ClaimStatus.SETTLED;
            claim.SettledAt = now;
            claim.Version++;
            db.ClaimActivities.Add(NewActivity(claim, ClaimStatus.PAID, ClaimStatus.SETTLED,
                "Claim settled", "Full settlement completed and claim closed.", actor, timeline.AddTicks(1)));
            db.OutboxEvents.Add(OutboxFactory.Create(claim, ClaimEventTypes.ClaimSettled, now));
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        else
        {
            db.OutboxEvents.Add(OutboxFactory.Create(claim, ClaimEventTypes.PaymentMade, now));
            await db.SaveChangesAsync(ct);
        }

        return await GetStaffClaimDetailInternalAsync(claimId, ct);
    }

    // ---------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------

    private async Task<Customer> LoadActorCustomerAsync(ActorContext actor, CancellationToken ct)
    {
        EnsureCustomerActor(actor);
        return await db.Customers.AsNoTracking()
                   .Include(c => c.Policies).ThenInclude(p => p.Claims)
                   .FirstOrDefaultAsync(c => c.Id == actor.CustomerId, ct)
               ?? throw new ApiException(StatusCodes.Status404NotFound, "Customer profile not found.");
    }

    private static void EnsureCustomerActor(ActorContext actor)
    {
        if (actor.Role != UserRole.CUSTOMER || actor.CustomerId is null)
        {
            throw new ApiException(StatusCodes.Status403Forbidden, "This operation is only available to customers.");
        }
    }

    private void AuthorizeOfficerClaimAccess(ActorContext actor, Claim claim)
    {
        if (actor.Role != UserRole.CLAIMS_OFFICER || actor.OfficerId is null)
        {
            throw new ApiException(StatusCodes.Status403Forbidden, "You do not have access to this claim.");
        }

        var assignedToMe = claim.AssignedOfficerId == actor.OfficerId;
        var availableInQueue = claim.AssignedOfficerId is null && claim.Status == ClaimStatus.NEW;
        if (!assignedToMe && !availableInQueue)
        {
            throw new ApiException(StatusCodes.Status403Forbidden, "You can only access claims assigned to you or available in the incoming queue.");
        }
    }

    private void AuthorizeWorkflowAccess(ActorContext actor, Claim claim)
    {
        if (actor.Role == UserRole.CLAIMS_MANAGER)
        {
            return;
        }

        if (actor.Role != UserRole.CLAIMS_OFFICER || actor.OfficerId is null)
        {
            throw new ApiException(StatusCodes.Status403Forbidden, "You do not have permission to perform this action.");
        }

        if (claim.AssignedOfficerId != actor.OfficerId)
        {
            throw new ApiException(StatusCodes.Status403Forbidden, "Only the assigned claims officer or a claims manager can perform this action.");
        }
    }

    private static void AuthorizeDocumentAccess(ActorContext actor, Claim claim, bool forWrite)
    {
        switch (actor.Role)
        {
            case UserRole.CUSTOMER:
                if (claim.CustomerId != actor.CustomerId)
                {
                    throw new ApiException(StatusCodes.Status404NotFound, "Claim not found.");
                }

                if (forWrite && claim.Status.IsTerminal())
                {
                    throw new ApiException(StatusCodes.Status409Conflict, "Documents can no longer be added to a closed claim.");
                }

                break;
            case UserRole.CLAIMS_OFFICER:
                var assignedToMe = claim.AssignedOfficerId == actor.OfficerId;
                var availableInQueue = claim.AssignedOfficerId is null && claim.Status == ClaimStatus.NEW;
                if (!assignedToMe && !availableInQueue)
                {
                    throw new ApiException(StatusCodes.Status403Forbidden, "You can only access documents for your assigned claims.");
                }

                break;
            case UserRole.CLAIMS_MANAGER:
                break;
            default:
                throw new ApiException(StatusCodes.Status403Forbidden, "You do not have access to this claim.");
        }
    }

    private async Task<Claim> LoadClaimForUpdateAsync(Guid claimId, CancellationToken ct)
    {
        return await db.Claims
                   .Include(c => c.Customer)
                   .Include(c => c.Policy)
                   .Include(c => c.AssignedOfficer)
                   .Include(c => c.Documents)
                   .Include(c => c.Assessments)
                   .Include(c => c.Payments)
                   .Include(c => c.ReserveHistory)
                   .Include(c => c.Activities)
                   .AsSplitQuery()
                   .FirstOrDefaultAsync(c => c.Id == claimId, ct)
               ?? throw new ApiException(StatusCodes.Status404NotFound, "Claim not found.");
    }

    private async Task<Claim> LoadClaimDetailReadAsync(Guid claimId, CancellationToken ct)
    {
        return await db.Claims.AsNoTracking()
                   .Include(c => c.Customer)
                   .Include(c => c.Policy)
                   .Include(c => c.AssignedOfficer)
                   .Include(c => c.Documents)
                   .Include(c => c.Assessments)
                   .Include(c => c.Payments)
                   .Include(c => c.ReserveHistory)
                   .Include(c => c.Activities)
                   .AsSplitQuery()
                   .FirstOrDefaultAsync(c => c.Id == claimId, ct)
               ?? throw new ApiException(StatusCodes.Status404NotFound, "Claim not found.");
    }

    private async Task<CustomerClaimDetailDto> GetCustomerClaimDetailInternalAsync(Guid claimId, CancellationToken ct)
    {
        var claim = await LoadClaimDetailReadAsync(claimId, ct);
        return ClaimMapper.ToCustomerDetail(claim, _fx);
    }

    private async Task<ClaimDetailDto> GetStaffClaimDetailInternalAsync(Guid claimId, CancellationToken ct)
    {
        var claim = await LoadClaimDetailReadAsync(claimId, ct);
        return ClaimMapper.ToStaffDetail(claim, _fx, Now);
    }

    private static IQueryable<Claim> ApplyCommonFilters(
        IQueryable<Claim> query, string? claimType, string? market, string? priority,
        string? search, DateOnly? dateFrom, DateOnly? dateTo)
    {
        var typeFilter = ParseOptionalEnum<ClaimType>(claimType, "claimType");
        if (typeFilter.HasValue)
        {
            query = query.Where(c => c.ClaimType == typeFilter.Value);
        }

        var priorityFilter = ParseOptionalEnum<ClaimPriority>(priority, "priority");
        if (priorityFilter.HasValue)
        {
            query = query.Where(c => c.Priority == priorityFilter.Value);
        }

        if (!string.IsNullOrWhiteSpace(market))
        {
            var normalizedMarket = market.Trim().ToUpperInvariant();
            query = query.Where(c => c.Market == normalizedMarket);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLowerInvariant();
            query = query.Where(c =>
                c.ClaimNumber.ToLower().Contains(term) ||
                c.Customer.FullName.ToLower().Contains(term) ||
                c.Policy.PolicyNumber.ToLower().Contains(term) ||
                c.Description.ToLower().Contains(term));
        }

        if (dateFrom.HasValue)
        {
            var from = new DateTimeOffset(dateFrom.Value.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            query = query.Where(c => c.CreatedAt >= from);
        }

        if (dateTo.HasValue)
        {
            var toExclusive = new DateTimeOffset(dateTo.Value.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            query = query.Where(c => c.CreatedAt < toExclusive);
        }

        return query;
    }

    private static TEnum? ParseOptionalEnum<TEnum>(string? value, string parameterName) where TEnum : struct, Enum
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (!Enum.TryParse<TEnum>(value.Trim(), ignoreCase: true, out var parsed))
        {
            throw new ApiException(StatusCodes.Status400BadRequest,
                $"Invalid {parameterName} '{value}'. Allowed values: {string.Join(", ", Enum.GetNames<TEnum>())}.");
        }

        return parsed;
    }

    private string ResolveStorageRoot()
    {
        var configured = string.IsNullOrWhiteSpace(_storage.RootPath) ? "App_Data/uploads" : _storage.RootPath;
        return Path.IsPathRooted(configured) ? configured : Path.Combine(environment.ContentRootPath, configured);
    }

    private static bool HasAtMostTwoDecimals(decimal value) => decimal.Round(value, 2) == value;

    private static ClaimActivity NewActivity(
        Claim claim, ClaimStatus? from, ClaimStatus to, string action, string? notes, ActorContext actor, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(),
        ClaimId = claim.Id,
        FromStatus = from,
        ToStatus = to,
        Action = action,
        Notes = notes,
        PerformedByUserId = actor.UserId,
        PerformedByName = actor.FullName,
        CreatedAt = now
    };
}
