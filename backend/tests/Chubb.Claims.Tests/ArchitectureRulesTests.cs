using System.Reflection;
using Chubb.Claims.Api.Controllers;
using Chubb.Claims.Api.Domain;
using Chubb.Claims.Api.Dtos;
using Chubb.Contracts;
using Chubb.Exposure.Data;
using Chubb.Exposure.Worker;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Chubb.Claims.Tests;

/// <summary>
/// Executable architecture rules. These tests guard the boundaries described in docs/ARCHITECTURE-RULES.md
/// so a future change cannot silently bypass a controller, leak exposure fields to customers or reverse
/// project dependencies.
/// </summary>
public sealed class ArchitectureRulesTests
{
    private static readonly Type[] Controllers =
    {
        typeof(AuthController),
        typeof(ClaimsController),
        typeof(CustomersController),
        typeof(PoliciesController),
        typeof(ManagerController)
    };

    private static readonly Type[] DomainEntityTypes =
    {
        typeof(User),
        typeof(Customer),
        typeof(ClaimsOfficer),
        typeof(Policy),
        typeof(Claim),
        typeof(ClaimDocument),
        typeof(ClaimAssessment),
        typeof(ClaimPayment),
        typeof(ReserveHistory),
        typeof(ClaimActivity),
        typeof(OutboxEvent)
    };

    [Fact]
    public void Given_ApiControllers_When_InspectingDependencies_Then_NoControllerDependsDirectlyOnDbContext()
    {
        foreach (var controller in Controllers)
        {
            var dependencies = controller
                .GetConstructors(BindingFlags.Public | BindingFlags.Instance)
                .SelectMany(c => c.GetParameters().Select(p => p.ParameterType))
                .Concat(controller.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                    .Select(f => f.FieldType))
                .ToList();

            Assert.DoesNotContain(dependencies, type => typeof(DbContext).IsAssignableFrom(type));
            Assert.DoesNotContain(dependencies, type => type.Namespace?.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal) == true);
        }
    }

    [Fact]
    public void Given_ManagerController_When_InspectingAuthorization_Then_EveryManagerRouteRequiresClaimsManagerRole()
    {
        var authorize = typeof(ManagerController).GetCustomAttribute<AuthorizeAttribute>(inherit: true);
        Assert.NotNull(authorize);
        Assert.Equal("CLAIMS_MANAGER", authorize!.Roles);

        var route = typeof(ManagerController).GetCustomAttribute<RouteAttribute>();
        Assert.NotNull(route);
        Assert.Equal("api/v1/manager", route!.Template);

        var allowsAnonymous = typeof(ManagerController)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Any(method => method.GetCustomAttribute<AllowAnonymousAttribute>(inherit: true) is not null);
        Assert.False(allowsAnonymous);
    }

    [Fact]
    public void Given_CustomerClaimDtos_When_InspectingProperties_Then_NoReserveExposureOrApproverFieldsArePresent()
    {
        var forbiddenTokens = new[] { "Reserve", "Exposure", "ApprovedByUserId" };

        foreach (var dtoType in new[] { typeof(CustomerClaimSummaryDto), typeof(CustomerClaimDetailDto) })
        {
            var propertyNames = dtoType.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Select(property => property.Name)
                .ToList();

            foreach (var token in forbiddenTokens)
            {
                Assert.DoesNotContain(propertyNames, name => name.Contains(token, StringComparison.OrdinalIgnoreCase));
            }
        }
    }

    [Fact]
    public void Given_DomainEntities_When_InspectingAttributes_Then_TheyStayFreeOfEfCoreAttributes()
    {
        foreach (var entityType in DomainEntityTypes)
        {
            var typeAttributes = entityType.GetCustomAttributes(inherit: true);
            Assert.DoesNotContain(typeAttributes, attribute => IsEfCoreAttribute(attribute));

            foreach (var property in entityType.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                var propertyAttributes = property.GetCustomAttributes(inherit: true);
                Assert.DoesNotContain(propertyAttributes, attribute => IsEfCoreAttribute(attribute));
            }
        }
    }

    [Fact]
    public void Given_BackendProjects_When_InspectingAssemblyReferences_Then_DependenciesPointInward()
    {
        var apiReferences = ReferencedAssemblyNames(typeof(ClaimsController));
        var workerReferences = ReferencedAssemblyNames(typeof(KafkaConsumerService));
        var exposureDataReferences = ReferencedAssemblyNames(typeof(ExposureDbContext));
        var contractsReferences = ReferencedAssemblyNames(typeof(ClaimEventPayload));

        Assert.DoesNotContain("Chubb.Exposure.Worker", apiReferences);
        Assert.DoesNotContain("Chubb.Claims.Api", workerReferences);
        Assert.DoesNotContain("Chubb.Claims.Api", exposureDataReferences);
        Assert.DoesNotContain("Chubb.Exposure.Worker", exposureDataReferences);
        Assert.DoesNotContain("Chubb.Claims.Api", contractsReferences);
        Assert.DoesNotContain("Chubb.Exposure.Worker", contractsReferences);
        Assert.DoesNotContain("Chubb.Exposure.Data", contractsReferences);
    }

    private static bool IsEfCoreAttribute(object attribute) =>
        attribute.GetType().Namespace?.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal) == true;

    private static HashSet<string> ReferencedAssemblyNames(Type type) =>
        type.Assembly.GetReferencedAssemblies()
            .Select(name => name.Name ?? string.Empty)
            .ToHashSet(StringComparer.Ordinal);
}
