using System.Text;
using Chubb.Claims.Api.Auth;
using Chubb.Claims.Api.Data;
using Chubb.Claims.Api.Domain;
using Chubb.Contracts;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Chubb.Claims.Api.Services;

public static class DbSeeder
{
    public static async Task SeedAsync(
        ClaimsDbContext db,
        IPasswordHasher<User> hasher,
        IHostEnvironment environment,
        IOptions<StorageOptions> storageOptions,
        ILogger logger,
        CancellationToken ct = default)
    {
        if (await db.Users.AnyAsync(ct))
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var year = now.Year;

        // ---------------------------------------------------------------
        // Staff
        // ---------------------------------------------------------------
        var managerUser = NewUser("sarah.tan@chubb.com", "Manager@123", "Sarah Tan", UserRole.CLAIMS_MANAGER, hasher, now);
        var danielUser = NewUser("daniel.lim@chubb.com", "Officer@123", "Daniel Lim", UserRole.CLAIMS_OFFICER, hasher, now);
        var priyaUser = NewUser("priya.nair@chubb.com", "Officer@123", "Priya Nair", UserRole.CLAIMS_OFFICER, hasher, now);
        var kenjiUser = NewUser("kenji.sato@chubb.com", "Officer@123", "Kenji Sato", UserRole.CLAIMS_OFFICER, hasher, now);
        db.Users.AddRange(managerUser, danielUser, priyaUser, kenjiUser);

        var daniel = new ClaimsOfficer
        {
            Id = Guid.NewGuid(), UserId = danielUser.Id, User = danielUser, FullName = danielUser.FullName,
            Email = danielUser.Email, Market = "APAC", ApprovalLimitMyr = 50_000m, CreatedAt = now.AddMonths(-18)
        };
        var priya = new ClaimsOfficer
        {
            Id = Guid.NewGuid(), UserId = priyaUser.Id, User = priyaUser, FullName = priyaUser.FullName,
            Email = priyaUser.Email, Market = "APAC", ApprovalLimitMyr = 25_000m, CreatedAt = now.AddMonths(-14)
        };
        var kenji = new ClaimsOfficer
        {
            Id = Guid.NewGuid(), UserId = kenjiUser.Id, User = kenjiUser, FullName = kenjiUser.FullName,
            Email = kenjiUser.Email, Market = "APAC", ApprovalLimitMyr = 15_000m, CreatedAt = now.AddMonths(-7)
        };
        db.Officers.AddRange(daniel, priya, kenji);

        // ---------------------------------------------------------------
        // Customers and policies
        // ---------------------------------------------------------------
        var aishaUser = NewUser("aisha.rahman@example.com", "Customer@123", "Aisha Rahman", UserRole.CUSTOMER, hasher, now);
        var minhUser = NewUser("minh.tran@example.com", "Customer@123", "Minh Tran", UserRole.CUSTOMER, hasher, now);
        var putriUser = NewUser("putri.santoso@example.com", "Customer@123", "Putri Santoso", UserRole.CUSTOMER, hasher, now);
        var jamesUser = NewUser("james.wong@example.com", "Customer@123", "James Wong", UserRole.CUSTOMER, hasher, now);
        var ananUser = NewUser("anan.suksawat@example.com", "Customer@123", "Anan Suksawat", UserRole.CUSTOMER, hasher, now);
        var mariaUser = NewUser("maria.santos@example.com", "Customer@123", "Maria Santos", UserRole.CUSTOMER, hasher, now);
        db.Users.AddRange(aishaUser, minhUser, putriUser, jamesUser, ananUser, mariaUser);

        var aisha = NewCustomer(aishaUser, "+60 12-338 4821", "MY", now.AddMonths(-20));
        var minh = NewCustomer(minhUser, "+84 90 123 45 67", "VN", now.AddMonths(-11));
        var putri = NewCustomer(putriUser, "+62 812-8800-2211", "ID", now.AddMonths(-16));
        var james = NewCustomer(jamesUser, "+65 9123 8821", "SG", now.AddMonths(-9));
        var anan = NewCustomer(ananUser, "+66 81 234 5678", "TH", now.AddMonths(-13));
        var maria = NewCustomer(mariaUser, "+63 917 555 0142", "PH", now.AddMonths(-10));
        db.Customers.AddRange(aisha, minh, putri, james, anan, maria);

        var activeStart = today.AddMonths(-6);
        var activeEnd = today.AddMonths(6);
        var vnStart = today.AddMonths(-4);
        var vnEnd = today.AddMonths(8);

        var aishaMotor = AddPolicy(db, aisha, $"MY-MOT-{year}-001", PolicyType.MOTOR, "Chubb Motor Comprehensive",
            "MY", "MYR", "2024 Honda City 1.5 V — registration WXY 4821, Petaling Jaya",
            120_000m, 1_000m, activeStart, activeEnd);
        var aishaProperty = AddPolicy(db, aisha, $"MY-PRP-{year}-002", PolicyType.PROPERTY, "Chubb HomeSafe",
            "MY", "MYR", "Double-storey terrace house, Petaling Jaya, Selangor",
            800_000m, 2_500m, activeStart, activeEnd);
        AddPolicy(db, aisha, $"MY-MOT-{year - 1}-009", PolicyType.MOTOR, "Chubb Motor Comprehensive (prior year)",
            "MY", "MYR", "2024 Honda City 1.5 V — registration WXY 4821",
            115_000m, 1_000m, today.AddMonths(-14), today.AddMonths(-2));

        var minhMotor = AddPolicy(db, minh, $"VN-MOT-{year}-011", PolicyType.MOTOR, "Chubb Motor Plus",
            "VN", "VND", "2023 Toyota Vios 1.5G — registration 51K-123.45, Ho Chi Minh City",
            650_000_000m, 2_000_000m, vnStart, vnEnd);
        var minhProperty = AddPolicy(db, minh, $"VN-PRP-{year}-012", PolicyType.PROPERTY, "Chubb Home Protection",
            "VN", "VND", "Apartment unit, Thu Duc City, Ho Chi Minh City",
            3_500_000_000m, 5_000_000m, vnStart, vnEnd);

        var putriProperty = AddPolicy(db, putri, $"ID-PRP-{year}-021", PolicyType.PROPERTY, "Chubb Property Protect",
            "ID", "IDR", "Warehouse and inventory, Bekasi, West Java",
            5_000_000_000m, 10_000_000m, activeStart, activeEnd);

        var jamesMotor = AddPolicy(db, james, $"SG-MOT-{year}-031", PolicyType.MOTOR, "Chubb Prestige Motor",
            "SG", "SGD", "2025 BMW 320i — registration SGX 8821K",
            220_000m, 1_500m, activeStart, activeEnd);

        var ananProperty = AddPolicy(db, anan, $"TH-PRP-{year}-041", PolicyType.PROPERTY, "Chubb Commercial Property",
            "TH", "THB", "Retail shophouse, Sukhumvit, Bangkok",
            18_000_000m, 50_000m, today.AddMonths(-5), today.AddMonths(7));
        var ananMotor = AddPolicy(db, anan, $"TH-MOT-{year}-042", PolicyType.MOTOR, "Chubb Motor Excellence",
            "TH", "THB", "2024 Isuzu D-Max Hi-Lander — registration 9กจ 4821 Bangkok",
            900_000m, 10_000m, today.AddMonths(-5), today.AddMonths(7));

        var mariaProperty = AddPolicy(db, maria, $"PH-PRP-{year}-051", PolicyType.PROPERTY, "Chubb HomeGuard",
            "PH", "PHP", "Residential house, Quezon City, Metro Manila",
            12_000_000m, 25_000m, today.AddMonths(-5), today.AddMonths(7));
        var mariaMotor = AddPolicy(db, maria, $"PH-MOT-{year}-052", PolicyType.MOTOR, "Chubb AutoSecure",
            "PH", "PHP", "2023 Mitsubishi Montero Sport — registration NGA 8821",
            2_800_000m, 15_000m, today.AddMonths(-4), today.AddMonths(8));

        // ---------------------------------------------------------------
        // Claims across six markets and every stage of the lifecycle
        // ---------------------------------------------------------------
        var claim1 = AddSeedClaim(db, aisha, aishaMotor, null, new SeedClaimSpec
        {
            Number = $"CLM-{year}-0001", ClaimType = ClaimType.MOTOR, IncidentDaysAgo = 12, DaysOld = 1,
            Description = "Rear-end collision at the Federal Highway exit during heavy rain. Rear bumper, boot lid and sensor assembly damaged; police report lodged at Petaling Jaya.",
            Claimed = 18_500m, Status = ClaimStatus.NEW, Priority = ClaimPriority.MEDIUM
        }, now, today);

        var claim2 = AddSeedClaim(db, minh, minhMotor, null, new SeedClaimSpec
        {
            Number = $"CLM-{year}-0002", ClaimType = ClaimType.MOTOR, IncidentDaysAgo = 10, DaysOld = 2,
            Description = "Side-impact collision with a delivery van at the Vo Van Kiet intersection. Front-left door, fender and headlamp require replacement.",
            Claimed = 48_000_000m, Status = ClaimStatus.NEW, Priority = ClaimPriority.MEDIUM
        }, now, today);

        var claim3 = AddSeedClaim(db, putri, putriProperty, null, new SeedClaimSpec
        {
            Number = $"CLM-{year}-0003", ClaimType = ClaimType.PROPERTY, IncidentDaysAgo = 7, DaysOld = 3,
            Description = "Flash flooding entered the Bekasi warehouse and damaged palletised stock. Initial inventory count and loss adjuster site notes attached.",
            Claimed = 850_000_000m, Status = ClaimStatus.NEW, Priority = ClaimPriority.CRITICAL
        }, now, today);

        var claim4 = AddSeedClaim(db, aisha, aishaProperty, daniel, new SeedClaimSpec
        {
            Number = $"CLM-{year}-0004", ClaimType = ClaimType.PROPERTY, IncidentDaysAgo = 9, DaysOld = 4,
            Description = "Kitchen fire caused by an electrical fault. Smoke damage to cabinets and ceiling; temporary accommodation required for three days.",
            Claimed = 42_000m, Status = ClaimStatus.ASSIGNED, Priority = ClaimPriority.HIGH
        }, now, today);

        var claim5 = AddSeedClaim(db, james, jamesMotor, daniel, new SeedClaimSpec
        {
            Number = $"CLM-{year}-0005", ClaimType = ClaimType.MOTOR, IncidentDaysAgo = 14, DaysOld = 6,
            Description = "Vehicle struck a carpark pillar while reversing at Marina Bay. Rear quarter panel and tail-light cluster damaged.",
            Claimed = 26_000m, Reserve = 14_000m, Status = ClaimStatus.UNDER_ASSESSMENT, Priority = ClaimPriority.HIGH,
            ReserveReason = "Initial reserve set after preliminary workshop estimate and damage review.",
            AssessmentNote = "Workshop estimate received. Awaiting confirmation of parts availability before finalising the recommendation."
        }, now, today);

        var claim6 = AddSeedClaim(db, anan, ananProperty, priya, new SeedClaimSpec
        {
            Number = $"CLM-{year}-0006", ClaimType = ClaimType.PROPERTY, IncidentDaysAgo = 18, DaysOld = 9,
            Description = "Roof and ceiling collapse following prolonged monsoon rain at the Sukhumvit retail unit. Inventory and fittings affected across the ground floor.",
            Claimed = 1_250_000m, Reserve = 900_000m, Status = ClaimStatus.PENDING_INFORMATION, Priority = ClaimPriority.CRITICAL,
            ReserveReason = "Provisional reserve based on loss adjuster's preliminary scope.",
            InfoRequest = "Please provide the police report, the structural engineer's assessment and a detailed repair quotation for the roof structure.",
            InfoRequestedAt = now.AddDays(-2),
            AssessmentNote = "Loss adjuster attended site. Policy coverage confirmed for monsoon-related roof damage; quantum pending documents."
        }, now, today);

        var claim7 = AddSeedClaim(db, maria, mariaMotor, priya, new SeedClaimSpec
        {
            Number = $"CLM-{year}-0007", ClaimType = ClaimType.MOTOR, IncidentDaysAgo = 21, DaysOld = 11,
            Description = "Collision with a concrete barrier along EDSA after avoiding a stray dog. Front bumper, radiator support and bonnet damaged.",
            Claimed = 520_000m, Reserve = 450_000m, Recommended = 450_000m,
            Status = ClaimStatus.PENDING_APPROVAL, Priority = ClaimPriority.HIGH,
            ReserveReason = "Reserve aligned with recommended repair estimate.",
            AssessmentNote = "Repair estimate validated against OEM parts pricing. Recommended settlement of PHP 450,000, which exceeds the officer's delegated authority.",
            AssessmentUser = priyaUser
        }, now, today);

        var claim8 = AddSeedClaim(db, minh, minhProperty, daniel, new SeedClaimSpec
        {
            Number = $"CLM-{year}-0008", ClaimType = ClaimType.PROPERTY, IncidentDaysAgo = 16, DaysOld = 8,
            Description = "Water leakage from the upper-floor unit caused damage to timber flooring, built-in wardrobes and the living room ceiling.",
            Claimed = 180_000_000m, Reserve = 140_000_000m, Recommended = 140_000_000m,
            Status = ClaimStatus.PENDING_APPROVAL, Priority = ClaimPriority.HIGH,
            ReserveReason = "Reserve aligned with recommended reinstatement costs.",
            AssessmentNote = "Contractor quotation and moisture readings reviewed. Recommended settlement of VND 140,000,000 submitted for approval.",
            AssessmentUser = danielUser
        }, now, today);

        var claim9 = AddSeedClaim(db, james, jamesMotor, daniel, new SeedClaimSpec
        {
            Number = $"CLM-{year}-0009", ClaimType = ClaimType.MOTOR, IncidentDaysAgo = 24, DaysOld = 15,
            Description = "Front bumper and grille damage after clipping a kerb at East Coast Park during wet weather. Vehicle remains drivable.",
            Claimed = 12_000m, Reserve = 9_500m, Approved = 9_500m, Recommended = 9_500m,
            Status = ClaimStatus.APPROVED, Priority = ClaimPriority.HIGH,
            ApprovedAt = now.AddDays(-3), ApproverUser = danielUser,
            ReserveReason = "Reserve aligned to approved repair cost.",
            AssessmentNote = "Two workshop quotations obtained. Recommended SGD 9,500 for bumper replacement, grille and paintwork.",
            AssessmentUser = danielUser
        }, now, today);

        var claim10 = AddSeedClaim(db, putri, putriProperty, priya, new SeedClaimSpec
        {
            Number = $"CLM-{year}-0010", ClaimType = ClaimType.PROPERTY, IncidentDaysAgo = 28, DaysOld = 20,
            Description = "Fire in the packaging area of the warehouse damaged racking, conveyor components and finished goods. Business interruption not claimed.",
            Claimed = 420_000_000m, Reserve = 310_000_000m, Approved = 310_000_000m, Recommended = 310_000_000m,
            Status = ClaimStatus.SETTLEMENT, Priority = ClaimPriority.HIGH,
            ApprovedAt = now.AddDays(-4), ApproverUser = managerUser,
            ReserveReason = "Reserve aligned to approved settlement.",
            AssessmentNote = "Fire investigator report and asset register reviewed. Recommended IDR 310,000,000; approved by Claims Manager as it exceeds officer authority.",
            AssessmentUser = priyaUser
        }, now, today);

        var claim11 = AddSeedClaim(db, anan, ananMotor, daniel, new SeedClaimSpec
        {
            Number = $"CLM-{year}-0011", ClaimType = ClaimType.MOTOR, IncidentDaysAgo = 36, DaysOld = 25,
            Description = "Pickup truck rolled onto its side on a wet highway near Ayutthaya. Cab bodywork, mirror and suspension components damaged.",
            Claimed = 620_000m, Reserve = 480_000m, Approved = 480_000m, Paid = 280_000m, Recommended = 480_000m,
            Status = ClaimStatus.PAID, Priority = ClaimPriority.HIGH,
            ApprovedAt = now.AddDays(-9), PaidAt = now.AddDays(-4), ApproverUser = danielUser,
            ReserveReason = "Reserve aligned to approved repair cost.",
            AssessmentNote = "Garage assessment confirms chassis inspection passed. Recommended THB 480,000 for body and suspension repairs.",
            AssessmentUser = danielUser,
            PaymentReference = $"PAY-{year}-0011-A", PaymentMethod = "Bank transfer"
        }, now, today);

        var claim12 = AddSeedClaim(db, maria, mariaProperty, priya, new SeedClaimSpec
        {
            Number = $"CLM-{year}-0012", ClaimType = ClaimType.PROPERTY, IncidentDaysAgo = 45, DaysOld = 30,
            Description = "Typhoon winds lifted roof sheeting and allowed rainwater into the upper floor of the Quezon City home. Ceiling, flooring and electrical fittings damaged.",
            Claimed = 1_800_000m, Reserve = 1_250_000m, Approved = 1_250_000m, Paid = 1_250_000m, Recommended = 1_250_000m,
            Status = ClaimStatus.SETTLED, Priority = ClaimPriority.CRITICAL,
            ApprovedAt = now.AddDays(-14), PaidAt = now.AddDays(-10), SettledAt = now.AddDays(-10), ApproverUser = managerUser,
            ReserveReason = "Reserve aligned to approved settlement.",
            AssessmentNote = "Loss adjuster and contractor quantities verified. Recommended PHP 1,250,000; approved by Claims Manager.",
            AssessmentUser = priyaUser,
            PaymentReference = $"PAY-{year}-0012-A", PaymentMethod = "Bank transfer"
        }, now, today);

        var claim13 = AddSeedClaim(db, aisha, aishaMotor, daniel, new SeedClaimSpec
        {
            Number = $"CLM-{year}-0013", ClaimType = ClaimType.MOTOR, IncidentDaysAgo = 30, DaysOld = 18,
            Description = "Scratch and dent to the rear door reported after the vehicle was parked overnight at a shopping mall.",
            Claimed = 9_800m, Status = ClaimStatus.REJECTED, Priority = ClaimPriority.MEDIUM,
            RejectedAt = now.AddDays(-6),
            RejectionReason = "Incident occurred outside the named driver endorsement and no covered peril applies under the policy.",
            AssessmentNote = "Driver endorsement and parking records reviewed; claim falls outside the policy cover."
        }, now, today);

        var claim14 = AddSeedClaim(db, james, jamesMotor, kenji, new SeedClaimSpec
        {
            Number = $"CLM-{year}-0014", ClaimType = ClaimType.MOTOR, IncidentDaysAgo = 5, DaysOld = 5,
            Description = "Windscreen cracked by road debris on the Ayer Rajah Expressway. No other vehicle involved and no injuries reported.",
            Claimed = 8_500m, Status = ClaimStatus.ASSIGNED, Priority = ClaimPriority.HIGH
        }, now, today);

        var claim15 = AddSeedClaim(db, minh, minhMotor, kenji, new SeedClaimSpec
        {
            Number = $"CLM-{year}-0015", ClaimType = ClaimType.MOTOR, IncidentDaysAgo = 6, DaysOld = 2,
            Description = "Minor collision at a traffic light on Dien Bien Phu Street. Rear bumper scratched and parking sensor damaged.",
            Claimed = 36_000_000m, Reserve = 22_000_000m, Status = ClaimStatus.CUSTOMER_RESPONDS, Priority = ClaimPriority.MEDIUM,
            ReserveReason = "Initial reserve based on repair estimate.",
            InfoRequest = "Please share the dashcam footage and a repair estimate from an approved garage.",
            InfoRequestedAt = now.AddDays(-1),
            CustomerResponse = "Dashcam footage and the repair estimate have been uploaded. The footage shows the collision occurred when the vehicle in front braked suddenly at the traffic light.",
            CustomerRespondedAt = now.AddHours(-6),
            AssessmentNote = "Initial assessment completed; dashcam footage requested to confirm liability."
        }, now, today);

        // ---------------------------------------------------------------
        // Sample supporting documents (real, downloadable PDFs)
        // ---------------------------------------------------------------
        AddDocument(db, environment, storageOptions.Value, claim1, "motor-accident-photos.pdf", "Photographs",
            aishaUser, now.AddHours(-20), "Motor accident photographs",
            "Claim: " + claim1.ClaimNumber,
            "Four photographs of rear bumper, boot lid and sensor damage.",
            "Police report reference: PJ-2026-88421.");
        AddDocument(db, environment, storageOptions.Value, claim4, "property-damage-report.pdf", "Loss report",
            aishaUser, now.AddDays(-3), "Property damage report",
            "Claim: " + claim4.ClaimNumber,
            "Kitchen fire confined to electrical outlet and cabinetry.",
            "Temporary accommodation invoice for three nights attached.");
        AddDocument(db, environment, storageOptions.Value, claim6, "loss-adjuster-report.pdf", "Loss adjuster report",
            ananUser, now.AddDays(-8), "Loss adjuster preliminary report",
            "Claim: " + claim6.ClaimNumber,
            "Preliminary loss adjuster scope for roof and ceiling reinstatement.");
        AddDocument(db, environment, storageOptions.Value, claim9, "repair-estimate.pdf", "Repair estimate",
            jamesUser, now.AddDays(-12), "Workshop repair estimate",
            "Claim: " + claim9.ClaimNumber,
            "Bumper replacement, grille, sensors and paintwork: SGD 9,500.");
        AddDocument(db, environment, storageOptions.Value, claim12, "settlement-statement.pdf", "Settlement statement",
            mariaUser, now.AddDays(-10), "Settlement statement",
            "Claim: " + claim12.ClaimNumber,
            "Approved and paid amount: PHP 1,250,000 via bank transfer.");

        await db.SaveChangesAsync(ct);
        logger.LogInformation("Seeded Chubb APAC demo data: {Users} users, {Policies} policies, {Claims} claims",
            await db.Users.CountAsync(ct), await db.Policies.CountAsync(ct), await db.Claims.CountAsync(ct));
    }

    private static User NewUser(string email, string password, string fullName, UserRole role,
        IPasswordHasher<User> hasher, DateTimeOffset now)
    {
        var user = new User
        {
            Id = Guid.NewGuid(),
            Email = email,
            FullName = fullName,
            Role = role,
            IsActive = true,
            CreatedAt = now.AddMonths(-12)
        };
        user.PasswordHash = hasher.HashPassword(user, password);
        return user;
    }

    private static Customer NewCustomer(User user, string phone, string market, DateTimeOffset createdAt) => new()
    {
        Id = Guid.NewGuid(),
        UserId = user.Id,
        User = user,
        FullName = user.FullName,
        Email = user.Email,
        Phone = phone,
        Market = market,
        CreatedAt = createdAt
    };

    private static Policy AddPolicy(ClaimsDbContext db, Customer customer, string policyNumber, PolicyType type,
        string product, string market, string currency, string risk, decimal coverage, decimal excess,
        DateOnly start, DateOnly end, bool isActive = true)
    {
        var policy = new Policy
        {
            Id = Guid.NewGuid(),
            PolicyNumber = policyNumber,
            CustomerId = customer.Id,
            PolicyType = type,
            ProductName = product,
            Market = market,
            Currency = currency,
            RiskDescription = risk,
            CoverageLimit = coverage,
            Excess = excess,
            StartDate = start,
            EndDate = end,
            IsActive = isActive,
            CreatedAt = start.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc)
        };
        db.Policies.Add(policy);
        return policy;
    }

    private static Claim AddSeedClaim(ClaimsDbContext db, Customer customer, Policy policy, ClaimsOfficer? officer,
        SeedClaimSpec spec, DateTimeOffset now, DateOnly today)
    {
        var createdAt = now.AddDays(-spec.DaysOld);
        var version = 1;
        if (spec.Status == ClaimStatus.REJECTED)
        {
            version = 2;
        }
        else
        {
            if (spec.Reserve > 0) version = 2;
            if (spec.Status is ClaimStatus.APPROVED or ClaimStatus.SETTLEMENT or ClaimStatus.PAID or ClaimStatus.SETTLED) version = 3;
            if (spec.Status is ClaimStatus.PAID or ClaimStatus.SETTLED) version = 4;
            if (spec.Status == ClaimStatus.SETTLED) version = 5;
        }

        var claim = new Claim
        {
            Id = Guid.NewGuid(),
            ClaimNumber = spec.Number,
            CustomerId = customer.Id,
            PolicyId = policy.Id,
            ClaimType = spec.ClaimType,
            Market = policy.Market,
            Currency = policy.Currency,
            IncidentDate = today.AddDays(-spec.IncidentDaysAgo),
            Description = spec.Description,
            ClaimedAmount = spec.Claimed,
            EstimatedReserve = spec.Reserve,
            ApprovedAmount = spec.Approved,
            TotalPaid = spec.Paid,
            Status = spec.Status,
            Priority = spec.Priority,
            AssignedOfficerId = officer?.Id,
            AssignedAt = officer is null ? null : createdAt.AddHours(3) > now ? now : createdAt.AddHours(3),
            InfoRequestMessage = spec.InfoRequest,
            InfoRequestedAt = spec.InfoRequestedAt,
            CustomerResponseMessage = spec.CustomerResponse,
            CustomerRespondedAt = spec.CustomerRespondedAt,
            ApprovedAt = spec.ApprovedAt,
            ApprovedByUserId = spec.ApproverUser?.Id,
            RejectedAt = spec.RejectedAt,
            RejectionReason = spec.RejectionReason,
            SettledAt = spec.SettledAt,
            CreatedAt = createdAt,
            UpdatedAt = now,
            Version = version
        };
        db.Claims.Add(claim);

        // Transactional outbox: one final-state snapshot per seeded claim so the worker projects current exposure.
        var eventType = spec.Status switch
        {
            ClaimStatus.NEW or ClaimStatus.ASSIGNED => ClaimEventTypes.ClaimSubmitted,
            ClaimStatus.REJECTED => ClaimEventTypes.ClaimRejected,
            ClaimStatus.APPROVED or ClaimStatus.SETTLEMENT => ClaimEventTypes.ClaimApproved,
            ClaimStatus.PAID => ClaimEventTypes.PaymentMade,
            ClaimStatus.SETTLED => ClaimEventTypes.ClaimSettled,
            _ => spec.Reserve > 0 ? ClaimEventTypes.ReserveChanged : ClaimEventTypes.ClaimSubmitted
        };
        DateTimeOffset? eventCandidate = spec.Status switch
        {
            ClaimStatus.SETTLED => spec.SettledAt,
            ClaimStatus.PAID => spec.PaidAt,
            ClaimStatus.APPROVED or ClaimStatus.SETTLEMENT => spec.ApprovedAt,
            ClaimStatus.REJECTED => spec.RejectedAt,
            _ => spec.Reserve > 0 ? now.AddHours(-6) : null
        };
        var occurredAt = eventCandidate.HasValue && eventCandidate.Value > createdAt ? eventCandidate.Value : createdAt.AddMinutes(5);
        db.OutboxEvents.Add(OutboxFactory.Create(claim, eventType, occurredAt));

        var actorName = spec.AssessmentUser?.FullName ?? officer?.FullName ?? "Claims system";
        var actorUserId = spec.AssessmentUser?.Id ?? officer?.UserId;

        if (spec.Reserve > 0 && spec.Status != ClaimStatus.REJECTED)
        {
            db.ReserveHistory.Add(new ReserveHistory
            {
                Id = Guid.NewGuid(),
                ClaimId = claim.Id,
                PreviousReserve = 0m,
                NewReserve = spec.Reserve,
                Reason = spec.ReserveReason ?? "Initial reserve set after assessment.",
                ChangedByUserId = actorUserId ?? customer.UserId,
                ChangedByName = actorName,
                ChangedAt = Lerp(createdAt, now, 0.35)
            });
        }

        if (spec.Paid > 0)
        {
            var paidAt = spec.PaidAt ?? now.AddDays(-2);
            db.ClaimPayments.Add(new ClaimPayment
            {
                Id = Guid.NewGuid(),
                ClaimId = claim.Id,
                Amount = spec.Paid,
                Currency = policy.Currency,
                PaymentReference = spec.PaymentReference ?? $"PAY-{now.Year}-{spec.Number[^4..]}-A",
                PaymentMethod = spec.PaymentMethod ?? "Bank transfer",
                Notes = "Seeded demo settlement payment.",
                RecordedByUserId = officer?.UserId ?? customer.UserId,
                RecordedByName = officer?.FullName ?? "Claims system",
                PaidAt = paidAt,
                CreatedAt = paidAt
            });
        }

        // Assessments
        if (spec.AssessmentNote is not null)
        {
            db.ClaimAssessments.Add(NewAssessment(claim, actorUserId, actorName, spec.AssessmentNote,
                spec.Recommended ?? (spec.Reserve > 0 ? spec.Reserve : null), "Assessment", Lerp(createdAt, now, 0.3)));
        }

        if (spec.Status is ClaimStatus.PENDING_INFORMATION or ClaimStatus.CUSTOMER_RESPONDS)
        {
            db.ClaimAssessments.Add(NewAssessment(claim, officer?.UserId, officer?.FullName ?? "Claims Officer",
                spec.InfoRequest ?? "Additional information requested.", null, "InfoRequested",
                spec.InfoRequestedAt ?? Lerp(createdAt, now, 0.45)));
        }

        if (spec.Status is ClaimStatus.PENDING_APPROVAL or ClaimStatus.APPROVED or ClaimStatus.SETTLEMENT or ClaimStatus.PAID or ClaimStatus.SETTLED)
        {
            var recommended = spec.Recommended ?? spec.Approved;
            db.ClaimAssessments.Add(NewAssessment(claim, actorUserId, actorName,
                $"Recommended settlement of {recommended:N2} {policy.Currency} submitted for approval.",
                recommended, "SubmittedForApproval", Lerp(createdAt, now, 0.55)));
            if (spec.Status is ClaimStatus.APPROVED or ClaimStatus.SETTLEMENT or ClaimStatus.PAID or ClaimStatus.SETTLED)
            {
                var approverName = spec.ApproverUser?.FullName ?? actorName;
                db.ClaimAssessments.Add(NewAssessment(claim, spec.ApproverUser?.Id, approverName,
                    $"Approved settlement of {spec.Approved:N2} {policy.Currency}.",
                    spec.Approved, "Approved", spec.ApprovedAt ?? Lerp(createdAt, now, 0.7)));
            }
        }

        if (spec.Status == ClaimStatus.REJECTED)
        {
            db.ClaimAssessments.Add(NewAssessment(claim, actorUserId, actorName,
                spec.RejectionReason ?? "Claim rejected.", null, "Rejected",
                spec.RejectedAt ?? Lerp(createdAt, now, 0.7)));
        }

        // Activity timeline
        var steps = new List<(ClaimStatus? From, ClaimStatus To, string Action, string? Notes, string By)>
        {
            (null, ClaimStatus.SUBMITTED, "Claim submitted", $"Claim {claim.ClaimNumber} submitted against policy {policy.PolicyNumber}.", customer.FullName),
            (ClaimStatus.SUBMITTED, ClaimStatus.NEW, "Queued for triage", "Claim entered the incoming claims queue for assignment.", customer.FullName)
        };

        if (officer is not null)
        {
            steps.Add((ClaimStatus.NEW, ClaimStatus.ASSIGNED, "Claim assigned", $"Assigned to {officer.FullName}.", "Sarah Tan"));
        }

        var hasAssessmentProgress = spec.Status is ClaimStatus.UNDER_ASSESSMENT or ClaimStatus.PENDING_INFORMATION
            or ClaimStatus.CUSTOMER_RESPONDS or ClaimStatus.ASSESSED or ClaimStatus.PENDING_APPROVAL
            or ClaimStatus.APPROVED or ClaimStatus.SETTLEMENT or ClaimStatus.PAID or ClaimStatus.SETTLED or ClaimStatus.REJECTED;
        if (hasAssessmentProgress)
        {
            steps.Add((ClaimStatus.ASSIGNED, ClaimStatus.UNDER_ASSESSMENT, "Assessment started",
                "Coverage, documents and quantum reviewed.", actorName));
        }

        if (spec.Status is ClaimStatus.PENDING_INFORMATION or ClaimStatus.CUSTOMER_RESPONDS)
        {
            steps.Add((ClaimStatus.UNDER_ASSESSMENT, ClaimStatus.PENDING_INFORMATION, "Additional information requested",
                spec.InfoRequest, officer?.FullName ?? "Claims Officer"));
        }

        if (spec.Status == ClaimStatus.CUSTOMER_RESPONDS)
        {
            steps.Add((ClaimStatus.PENDING_INFORMATION, ClaimStatus.CUSTOMER_RESPONDS, "Customer responded to information request",
                spec.CustomerResponse, customer.FullName));
        }

        if (spec.Status is ClaimStatus.PENDING_APPROVAL or ClaimStatus.APPROVED or ClaimStatus.SETTLEMENT or ClaimStatus.PAID or ClaimStatus.SETTLED)
        {
            steps.Add((ClaimStatus.UNDER_ASSESSMENT, ClaimStatus.ASSESSED, "Assessment completed",
                "Recommended settlement amount recorded.", actorName));
            steps.Add((ClaimStatus.ASSESSED, ClaimStatus.PENDING_APPROVAL, "Submitted for approval",
                $"Recommended amount: {spec.Recommended ?? spec.Approved:N2} {policy.Currency}.", actorName));
        }

        if (spec.Status is ClaimStatus.APPROVED or ClaimStatus.SETTLEMENT or ClaimStatus.PAID or ClaimStatus.SETTLED)
        {
            steps.Add((ClaimStatus.PENDING_APPROVAL, ClaimStatus.APPROVED, "Claim approved",
                $"Approved amount: {spec.Approved:N2} {policy.Currency}.", spec.ApproverUser?.FullName ?? actorName));
        }

        if (spec.Status is ClaimStatus.SETTLEMENT or ClaimStatus.PAID or ClaimStatus.SETTLED)
        {
            steps.Add((ClaimStatus.APPROVED, ClaimStatus.SETTLEMENT, "Settlement initiated",
                "Settlement processing started.", officer?.FullName ?? actorName));
        }

        if (spec.Status is ClaimStatus.PAID or ClaimStatus.SETTLED)
        {
            steps.Add((ClaimStatus.SETTLEMENT, ClaimStatus.PAID, "Payment recorded",
                $"Paid {spec.Paid:N2} {policy.Currency}. Reference: {spec.PaymentReference ?? "bank transfer"}.", officer?.FullName ?? actorName));
        }

        if (spec.Status == ClaimStatus.SETTLED)
        {
            steps.Add((ClaimStatus.PAID, ClaimStatus.SETTLED, "Claim settled", "Full settlement completed and claim closed.", officer?.FullName ?? actorName));
        }

        if (spec.Status == ClaimStatus.REJECTED)
        {
            steps.Add((ClaimStatus.UNDER_ASSESSMENT, ClaimStatus.REJECTED, "Claim rejected", spec.RejectionReason, actorName));
        }

        for (var i = 0; i < steps.Count; i++)
        {
            var step = steps[i];
            var when = i < 2 ? createdAt.AddMinutes(2 + i * 3) : Lerp(createdAt, now, (i + 0.5) / steps.Count);
            db.ClaimActivities.Add(new ClaimActivity
            {
                Id = Guid.NewGuid(),
                ClaimId = claim.Id,
                FromStatus = step.From,
                ToStatus = step.To,
                Action = step.Action,
                Notes = step.Notes,
                PerformedByUserId = step.By == customer.FullName ? customer.UserId : officer?.UserId ?? spec.ApproverUser?.Id,
                PerformedByName = step.By,
                CreatedAt = when > now ? now : when
            });
        }

        return claim;
    }

    private static ClaimAssessment NewAssessment(Claim claim, Guid? userId, string name, string notes,
        decimal? recommended, string decision, DateTimeOffset createdAt) => new()
    {
        Id = Guid.NewGuid(),
        ClaimId = claim.Id,
        AssessorUserId = userId ?? Guid.Empty,
        AssessorName = name,
        AssessmentNotes = notes,
        RecommendedAmount = recommended,
        Decision = decision,
        CreatedAt = createdAt > DateTimeOffset.UtcNow ? DateTimeOffset.UtcNow : createdAt
    };

    private static void AddDocument(ClaimsDbContext db, IHostEnvironment environment, StorageOptions storage,
        Claim claim, string fileName, string documentType, User uploadedBy, DateTimeOffset uploadedAt,
        string pdfTitle, params string[] pdfLines)
    {
        var configured = string.IsNullOrWhiteSpace(storage.RootPath) ? "App_Data/uploads" : storage.RootPath;
        var root = Path.IsPathRooted(configured) ? configured : Path.Combine(environment.ContentRootPath, configured);
        var directory = Path.Combine(root, claim.Id.ToString("N"));
        Directory.CreateDirectory(directory);
        var storedName = $"{Guid.NewGuid():N}.pdf";
        var bytes = BuildSimplePdf(pdfTitle, pdfLines);
        File.WriteAllBytes(Path.Combine(directory, storedName), bytes);

        db.ClaimDocuments.Add(new ClaimDocument
        {
            Id = Guid.NewGuid(),
            ClaimId = claim.Id,
            FileName = fileName,
            StoredName = storedName,
            ContentType = "application/pdf",
            FileSize = bytes.Length,
            DocumentType = documentType,
            UploadedByUserId = uploadedBy.Id,
            UploadedByName = uploadedBy.FullName,
            UploadedAt = uploadedAt
        });
    }

    private static byte[] BuildSimplePdf(string title, IEnumerable<string> lines)
    {
        static string Escape(string value) => value.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)");
        var stream = new StringBuilder();
        stream.Append("BT\n/F1 18 Tf\n72 720 Td\n(").Append(Escape(title)).Append(") Tj\n/F1 11 Tf\n");
        var y = 690;
        foreach (var line in lines)
        {
            stream.Append("1 0 0 1 72 ").Append(y).Append(" Tm\n(").Append(Escape(line)).Append(") Tj\n");
            y -= 22;
        }

        stream.Append("ET\n");
        var streamText = stream.ToString();
        var objects = new[]
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>",
            $"<< /Length {Encoding.ASCII.GetByteCount(streamText)} >>\nstream\n{streamText}endstream",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"
        };

        var pdf = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Length; i++)
        {
            offsets.Add(Encoding.ASCII.GetByteCount(pdf.ToString()));
            pdf.Append(i + 1).Append(" 0 obj\n").Append(objects[i]).Append("\nendobj\n");
        }

        var xrefPosition = Encoding.ASCII.GetByteCount(pdf.ToString());
        pdf.Append("xref\n0 ").Append(objects.Length + 1).Append("\n0000000000 65535 f \n");
        foreach (var offset in offsets)
        {
            pdf.Append(offset.ToString("D10")).Append(" 00000 n \n");
        }

        pdf.Append("trailer\n<< /Size ").Append(objects.Length + 1).Append(" /Root 1 0 R >>\nstartxref\n")
            .Append(xrefPosition).Append("\n%%EOF\n");
        return Encoding.ASCII.GetBytes(pdf.ToString());
    }

    private static DateTimeOffset Lerp(DateTimeOffset start, DateTimeOffset end, double fraction)
    {
        var ticks = (long)((end - start).Ticks * Math.Clamp(fraction, 0, 1));
        return start.AddTicks(ticks);
    }

    private sealed class SeedClaimSpec
    {
        public required string Number { get; init; }
        public required ClaimType ClaimType { get; init; }
        public required int IncidentDaysAgo { get; init; }
        public required string Description { get; init; }
        public required decimal Claimed { get; init; }
        public decimal Reserve { get; init; }
        public decimal Approved { get; init; }
        public decimal Paid { get; init; }
        public required ClaimStatus Status { get; init; }
        public ClaimPriority Priority { get; init; } = ClaimPriority.MEDIUM;
        public required int DaysOld { get; init; }
        public string? InfoRequest { get; init; }
        public DateTimeOffset? InfoRequestedAt { get; init; }
        public string? CustomerResponse { get; init; }
        public DateTimeOffset? CustomerRespondedAt { get; init; }
        public string? RejectionReason { get; init; }
        public DateTimeOffset? RejectedAt { get; init; }
        public DateTimeOffset? ApprovedAt { get; init; }
        public DateTimeOffset? PaidAt { get; init; }
        public DateTimeOffset? SettledAt { get; init; }
        public User? ApproverUser { get; init; }
        public User? AssessmentUser { get; init; }
        public string? AssessmentNote { get; init; }
        public decimal? Recommended { get; init; }
        public string? PaymentReference { get; init; }
        public string? PaymentMethod { get; init; }
        public string? ReserveReason { get; init; }
    }
}
