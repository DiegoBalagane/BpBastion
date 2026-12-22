using System.Reflection;
using Mono.Cecil;
using Mono.Cecil.Cil;
using NetArchTest.Rules;
using static BpBastion.ArchitectureTests.Solution;

namespace BpBastion.ArchitectureTests;

public class NamingAndPurityTests
{
    // ---- Naming ----

    [Fact]
    public void ApplicationHandlers_AreSealedPublicClasses_WithAnAsyncEntryPoint()
    {
        var handlers = ApplicationAsm.GetExportedTypes().Where(t => t.Name.EndsWith("Handler", StringComparison.Ordinal)).ToList();

        handlers.ShouldNotBeEmpty();
        foreach (var handler in handlers)
        {
            (handler.IsClass && handler.IsSealed && !handler.IsAbstract).ShouldBeTrue($"{handler.Name} must be a sealed class");
            handler.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .ShouldContain(m => m.Name.StartsWith("Handle", StringComparison.Ordinal) && m.Name.EndsWith("Async", StringComparison.Ordinal),
                    $"{handler.Name} needs a Handle*Async method");
        }
    }

    [Fact]
    public void ApplicationHandlers_LiveOnlyInTheApplicationAssembly()
    {
        // Handlers are use cases; adapters in Infrastructure must not grow their own "Handler" classes by accident.
        var result = Types.InAssembly(InfrastructureAsm).That().HaveNameEndingWith("Handler").GetTypes()
            .Where(t => !t.Name.Contains("Exception", StringComparison.Ordinal)).ToList();

        result.ShouldBeEmpty();
    }

    [Fact]
    public void WorkerConsumers_ImplementIConsumer_AndEveryIConsumerIsNamedConsumer()
    {
        var types = WorkerAsm.GetTypes().Where(t => t.IsClass && !t.IsAbstract).ToList();
        var implementsConsumer = types.Where(ImplementsIConsumer).ToList();
        var namedConsumer = types.Where(t => t.Name.EndsWith("Consumer", StringComparison.Ordinal)).ToList();

        implementsConsumer.ShouldNotBeEmpty();
        implementsConsumer.Select(t => t.FullName!).Where(n => !n.EndsWith("Consumer", StringComparison.Ordinal)).ShouldBeEmpty();
        namedConsumer.ShouldAllBe(t => ImplementsIConsumer(t), "a *Consumer class must actually consume a message");
    }

    [Fact]
    public void DomainEventListeners_AreNamedListener_AndLiveInApplication()
    {
        var listeners = ApplicationAsm.GetTypes()
            .Where(t => t.IsClass && t.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition().Name.StartsWith("IDomainEventListener", StringComparison.Ordinal)))
            .ToList();

        listeners.ShouldNotBeEmpty();
        listeners.ShouldAllBe(t => t.Name.EndsWith("Listener", StringComparison.Ordinal));
    }

    [Fact]
    public void Ports_AreInterfacesInApplication_ImplementedInInfrastructure()
    {
        var ports = ApplicationAsm.GetExportedTypes().Where(t => t.IsInterface && t.Name.EndsWith("Repository", StringComparison.Ordinal)).ToList();

        ports.ShouldNotBeEmpty();
        foreach (var port in ports)
        {
            InfrastructureAsm.GetTypes().ShouldContain(
                t => t.IsClass && !t.IsAbstract && port.IsAssignableFrom(t), $"{port.Name} has no Infrastructure implementation");
        }
    }

    [Fact]
    public void RepositoryImplementations_AreNamedRepository_AndNotPublicSurface()
    {
        var implementations = InfrastructureAsm.GetTypes()
            .Where(t => t.IsClass && !t.IsAbstract && t.GetInterfaces().Any(i => i.Namespace?.StartsWith("BpBastion.Application", StringComparison.Ordinal) == true && i.Name.EndsWith("Repository", StringComparison.Ordinal)))
            .ToList();

        implementations.ShouldNotBeEmpty();
        implementations.ShouldAllBe(t => t.Name.EndsWith("Repository", StringComparison.Ordinal));
    }

    // ---- Time purity (TimeProvider is the only clock; CLAUDE.md "testable code") ----

    private static readonly HashSet<string> AmbientClockMembers =
    [
        "System.DateTime::get_Now", "System.DateTime::get_UtcNow", "System.DateTime::get_Today",
        "System.DateTimeOffset::get_Now", "System.DateTimeOffset::get_UtcNow",
    ];

    [Theory]
    [InlineData("Domain")]
    [InlineData("Application")]
    [InlineData("Infrastructure")]
    public void NoAmbientClockCalls_InDomainApplicationOrInfrastructure(string layer)
    {
        var assembly = layer switch
        {
            "Domain" => DomainAsm,
            "Application" => ApplicationAsm,
            _ => InfrastructureAsm,
        };

        AmbientClockCalls(assembly).ShouldBeEmpty("use the injected TimeProvider instead of DateTime.Now / UtcNow");
    }

    [Fact]
    public void AmbientClockScanner_ActuallyDetectsADateTimeUtcNowCall()
    {
        // Guards the rule above against silently scanning nothing: the test assembly itself calls DateTime.UtcNow here.
        AmbientClockCalls(typeof(NamingAndPurityTests).Assembly).ShouldContain(c => c.Contains(nameof(Offender), StringComparison.Ordinal));
    }

    private static DateTime Offender() => DateTime.UtcNow;

    private static bool ImplementsIConsumer(Type type) =>
        type.GetInterfaces().Any(i => i.Namespace == "MassTransit" && i.Name == "IConsumer`1");

    private static List<string> AmbientClockCalls(Assembly assembly)
    {
        using var module = ModuleDefinition.ReadModule(assembly.Location);
        var offenders = new List<string>();
        // `dotnet test --collect` weaves a tracker that reads the clock into the assembly under test.
        var types = module.GetTypes().Where(t => !t.FullName.StartsWith("Coverlet.", StringComparison.Ordinal));
        foreach (var method in types.SelectMany(t => t.Methods).Where(m => m.HasBody))
        {
            foreach (var instruction in method.Body.Instructions.Where(i => i.OpCode.Code is Code.Call or Code.Callvirt))
            {
                var target = (MethodReference)instruction.Operand;
                if (AmbientClockMembers.Contains($"{target.DeclaringType.FullName}::{target.Name}"))
                {
                    offenders.Add($"{method.DeclaringType.FullName}.{method.Name} calls {target.DeclaringType.Name}.{target.Name}");
                }
            }
        }

        return offenders;
    }
}
