using System.Reflection;
using static BpBastion.ArchitectureTests.Solution;

namespace BpBastion.ArchitectureTests;

/// <summary>ADR 0019 / privacy: integration messages carry ids, dates and keys only, and are immutable data.</summary>
public class ContractShapeTests
{
    private static readonly string[] HealthDataNames =
        ["systolic", "diastolic", "pulse", "note", "bloodpressure", "email", "password", "displayname"];

    private static IEnumerable<Type> PublicTypes => ContractsAsm.GetExportedTypes();

    private static bool IsRecord(Type type) =>
        type.GetProperty("EqualityContract", BindingFlags.Instance | BindingFlags.NonPublic) is not null;

    [Fact]
    public void EveryContractIsASealedRecordOrAStaticConstantsHolder()
    {
        foreach (var type in PublicTypes)
        {
            var isStatic = type.IsAbstract && type.IsSealed;
            (isStatic || (IsRecord(type) && type.IsSealed)).ShouldBeTrue($"{type.Name} must be a sealed record or a static class");
        }
    }

    [Fact]
    public void ContractRecords_HoldNoLogic_OnlyTheirPositionalProperties()
    {
        foreach (var type in PublicTypes.Where(IsRecord))
        {
            var userMethods = type.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.DeclaredOnly)
                .Where(m => !m.IsSpecialName && m.Name is not ("Deconstruct" or "Equals" or "GetHashCode" or "ToString" or "<Clone>$" or "PrintMembers"));

            userMethods.ShouldBeEmpty($"{type.Name} must not contain behavior");
        }
    }

    [Fact]
    public void ContractProperties_AreBclValueTypes_NeverDomainObjects()
    {
        foreach (var property in PublicTypes.Where(IsRecord).SelectMany(t => t.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)))
        {
            var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
            (type.Namespace == "System" || type.IsEnum && type.Assembly == ContractsAsm)
                .ShouldBeTrue($"{property.DeclaringType!.Name}.{property.Name} has the non-primitive type {type.FullName}");
        }
    }

    [Fact]
    public void ContractProperties_NeverCarryHealthDataOrPii()
    {
        foreach (var property in PublicTypes.Where(IsRecord).SelectMany(t => t.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)))
        {
            HealthDataNames.ShouldNotContain(property.Name.ToLowerInvariant(), $"{property.DeclaringType!.Name}.{property.Name}");
        }
    }

    [Fact]
    public void EveryMessageCarriesTheUserOrIsAnAlertIdentity()
    {
        // Every command/event that the consumers act on must name its owner so erased users' messages can be discarded.
        foreach (var type in PublicTypes.Where(IsRecord))
        {
            type.GetProperties().Select(p => p.Name).ShouldContain(
                n => n == "UserId", $"{type.Name} must carry UserId (privacy: owner scoping and erasure)");
        }
    }
}
