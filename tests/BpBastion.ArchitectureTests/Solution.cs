using System.Reflection;
using System.Xml.Linq;
using BpBastion.Application.Measurements;
using BpBastion.Contracts.Alerts;
using BpBastion.Domain.Measurements;
using BpBastion.Infrastructure.Persistence;

namespace BpBastion.ArchitectureTests;

/// <summary>The assemblies and project files under test.</summary>
internal static class Solution
{
    public static readonly Assembly DomainAsm = typeof(MeasurementDay).Assembly;

    public static readonly Assembly ApplicationAsm = typeof(RecordReadingHandler).Assembly;

    public static readonly Assembly ContractsAsm = typeof(AlertRaised).Assembly;

    public static readonly Assembly InfrastructureAsm = typeof(BpDbContext).Assembly;

    public static readonly Assembly ApiAsm = Assembly.Load("BpBastion.Api");

    public static readonly Assembly WorkerAsm = Assembly.Load("BpBastion.Worker");

    public static string Root { get; } = FindRoot();

    /// <summary>Project, package and framework references declared in src/&lt;project&gt;/&lt;project&gt;.csproj.</summary>
    public static (List<string> Projects, List<string> Packages, List<string> Frameworks) References(string project)
    {
        var path = Path.Combine(Root, "src", project, project + ".csproj");
        var doc = XDocument.Load(path);
        List<string> Includes(string element) =>
        [
            .. doc.Descendants(element).Select(e => (string?)e.Attribute("Include")).OfType<string>(),
        ];

        return (
            [.. Includes("ProjectReference").Select(p => Path.GetFileNameWithoutExtension(p.Replace('\\', '/')))],
            Includes("PackageReference"),
            Includes("FrameworkReference"));
    }

    public static IEnumerable<string> ReferencedBpAssemblies(Assembly assembly) =>
        assembly.GetReferencedAssemblies().Select(a => a.Name!).Where(n => n.StartsWith("BpBastion.", StringComparison.Ordinal));

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "BpBastion.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("BpBastion.slnx not found above the test output.");
    }
}
