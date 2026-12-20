using NetArchTest.Rules;
using static BpBastion.ArchitectureTests.Solution;

namespace BpBastion.ArchitectureTests;

/// <summary>NFR-ARCH: Domain ← Application ← Infrastructure / Api / Worker; Contracts is a leaf (see CLAUDE.md "Repository layout").</summary>
public class LayerDependencyTests
{
    private static readonly string[] OuterLayers =
    [
        "BpBastion.Application", "BpBastion.Infrastructure", "BpBastion.Api", "BpBastion.Worker", "BpBastion.Contracts",
    ];

    private static readonly string[] HostsAndInfrastructure = ["BpBastion.Infrastructure", "BpBastion.Api", "BpBastion.Worker"];

    private static readonly string[] InfrastructureFrameworks =
    [
        "Microsoft.EntityFrameworkCore", "Microsoft.AspNetCore", "Microsoft.Extensions.DependencyInjection", "Microsoft.Extensions.Logging",
        "Dapper", "MassTransit", "Quartz", "Serilog", "OpenTelemetry", "MailKit", "MimeKit", "QuestPDF", "Microsoft.ML", "Microsoft.Data.SqlClient",
    ];

    private static void ShouldHaveNoViolations(TestResult result, string because)
    {
        var offenders = result.FailingTypeNames ?? [];
        offenders.ShouldBeEmpty(because);
    }

    // ---- Domain ----

    [Fact]
    public void Domain_ProjectFile_DeclaresNoReferencesAtAll()
    {
        var (projects, packages, frameworks) = References("BpBastion.Domain");

        projects.ShouldBeEmpty();
        packages.ShouldBeEmpty();
        frameworks.ShouldBeEmpty();
    }

    [Fact]
    public void Domain_AssemblyReferencesOnlyTheBaseClassLibrary()
    {
        var references = DomainAsm.GetReferencedAssemblies().Select(a => a.Name!).ToList();

        references.ShouldAllBe(n => n.StartsWith("System", StringComparison.Ordinal) || n == "netstandard" || n == "mscorlib");
    }

    [Fact]
    public void Domain_TypesDoNotDependOnAnyOtherLayerOrFramework()
    {
        var result = Types.InAssembly(DomainAsm).ShouldNot().HaveDependencyOnAny([.. OuterLayers, .. InfrastructureFrameworks]).GetResult();

        ShouldHaveNoViolations(result, "the domain must stay free of outer layers and frameworks");
    }

    // ---- Application ----

    [Fact]
    public void Application_ProjectFile_ReferencesOnlyDomainAndContracts_AndNoPackages()
    {
        var (projects, packages, _) = References("BpBastion.Application");

        projects.OrderBy(p => p, StringComparer.Ordinal).ShouldBe(["BpBastion.Contracts", "BpBastion.Domain"]);
        packages.ShouldBeEmpty();
    }

    [Fact]
    public void Application_AssemblyDoesNotReferenceOuterProjects()
    {
        var referenced = ReferencedBpAssemblies(ApplicationAsm).ToList();

        referenced.ShouldContain("BpBastion.Domain");
        referenced.Except(["BpBastion.Domain", "BpBastion.Contracts"]).ShouldBeEmpty();
    }

    [Fact]
    public void Application_TypesDoNotDependOnInfrastructureApiWorkerOrInfrastructureFrameworks()
    {
        var result = Types.InAssembly(ApplicationAsm).ShouldNot().HaveDependencyOnAny([.. HostsAndInfrastructure, .. InfrastructureFrameworks]).GetResult();

        ShouldHaveNoViolations(result, "ports live in Application, adapters in Infrastructure");
    }

    // ---- Infrastructure ----

    [Fact]
    public void Infrastructure_ProjectFile_DoesNotReferenceApiOrWorker()
    {
        var (projects, _, _) = References("BpBastion.Infrastructure");

        projects.ShouldNotContain("BpBastion.Api");
        projects.ShouldNotContain("BpBastion.Worker");
        projects.OrderBy(p => p, StringComparer.Ordinal).ShouldBe(["BpBastion.Application", "BpBastion.Contracts"]);
    }

    [Fact]
    public void Infrastructure_TypesDoNotDependOnApiOrWorker()
    {
        var result = Types.InAssembly(InfrastructureAsm).ShouldNot().HaveDependencyOnAny("BpBastion.Api", "BpBastion.Worker").GetResult();

        ShouldHaveNoViolations(result, "adapters must not know their hosts");
    }

    // ---- Hosts ----

    [Fact]
    public void ApiAndWorker_DoNotReferenceEachOther()
    {
        References("BpBastion.Api").Projects.ShouldNotContain("BpBastion.Worker");
        References("BpBastion.Worker").Projects.ShouldNotContain("BpBastion.Api");
        ReferencedBpAssemblies(ApiAsm).ShouldNotContain("BpBastion.Worker");
        ReferencedBpAssemblies(WorkerAsm).ShouldNotContain("BpBastion.Api");
    }

    [Fact]
    public void NothingInsideTheCoreReferencesAHost()
    {
        foreach (var assembly in new[] { DomainAsm, ApplicationAsm, ContractsAsm, InfrastructureAsm })
        {
            ReferencedBpAssemblies(assembly).ShouldNotContain("BpBastion.Api");
            ReferencedBpAssemblies(assembly).ShouldNotContain("BpBastion.Worker");
        }
    }

    // ---- Contracts ----

    [Fact]
    public void Contracts_ProjectFile_DeclaresNoReferencesAtAll()
    {
        var (projects, packages, frameworks) = References("BpBastion.Contracts");

        projects.ShouldBeEmpty();
        packages.ShouldBeEmpty();
        frameworks.ShouldBeEmpty();
    }

    [Fact]
    public void Contracts_AssemblyReferencesOnlyTheBaseClassLibrary()
    {
        ContractsAsm.GetReferencedAssemblies().Select(a => a.Name!)
            .ShouldAllBe(n => n.StartsWith("System", StringComparison.Ordinal) || n == "netstandard" || n == "mscorlib");
    }
}
