using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using MassTransit;
using MassTransit.Serialization;
using static BpBastion.ArchitectureTests.Solution;

namespace BpBastion.ArchitectureTests;

/// <summary>
/// ADR 0019: contracts change only by addition. Each message has a committed golden file with its wire name and JSON.
/// Everything in the golden file must still be produced, and the old JSON must still be readable; a new member is
/// allowed. Run with <c>UPDATE_GOLDEN=1</c> to write the files of a NEW message.
/// </summary>
public class ContractSnapshotTests
{
    private static readonly Type[] Messages =
        [.. ContractsAsm.GetExportedTypes().Where(t => !(t.IsAbstract && t.IsSealed)).OrderBy(t => t.FullName, StringComparer.Ordinal)];

    public static TheoryData<string> MessageNames => [.. Messages.Select(t => t.FullName!)];

    [Theory]
    [MemberData(nameof(MessageNames))]
    public void SerializedMessage_StillContainsEverythingInItsGoldenFile(string typeName)
    {
        var type = Messages.Single(t => t.FullName == typeName);
        var path = Path.Combine(GoldenFolder(), typeName + ".json");
        if (Environment.GetEnvironmentVariable("UPDATE_GOLDEN") == "1" && !File.Exists(path))
        {
            var created = new JsonObject { ["urn"] = MessageUrn.ForTypeString(type), ["message"] = Serialize(Sample(type), type) };
            File.WriteAllText(path, created.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
        }

        File.Exists(path).ShouldBeTrue($"no golden file for {typeName}; see the class comment");
        var golden = JsonNode.Parse(File.ReadAllText(path))!.AsObject();

        MessageUrn.ForTypeString(type).ShouldBe(golden["urn"]!.GetValue<string>(), "the wire name of a message never changes");
        var expected = golden["message"]!.AsObject();

        // Producer side: what consumers of the old shape read is still written, with the same JSON form.
        ShouldContain(Serialize(Sample(type), type), expected, typeName);

        // Consumer side: a message published before this build (still queued) is read without loss.
        var read = expected.Deserialize(type, SystemTextJsonMessageSerializer.Options)!;
        ShouldContain(Serialize(read, type), expected, typeName + " (deserialized)");
    }

    [Fact]
    public void EveryGoldenFileStillHasItsMessageType()
    {
        var files = Directory.GetFiles(GoldenFolder(), "*.json").Select(Path.GetFileNameWithoutExtension);

        files.ShouldBe(Messages.Select(t => t.FullName), ignoreOrder: true, "a message type was removed or renamed");
    }

    private static void ShouldContain(JsonObject actual, JsonObject expected, string what)
    {
        foreach (var (name, value) in expected)
        {
            actual.ContainsKey(name).ShouldBeTrue($"{what}: member '{name}' is gone");
            (actual[name]?.ToJsonString()).ShouldBe(value?.ToJsonString(), $"{what}: member '{name}' changed");
        }
    }

    private static JsonObject Serialize(object message, Type type) =>
        JsonSerializer.SerializeToNode(message, type, SystemTextJsonMessageSerializer.Options)!.AsObject();

    /// <summary>A value per member that depends only on its name and type, so adding a member changes nothing else.</summary>
    private static object Sample(Type type)
    {
        var constructor = type.GetConstructors().Single();
        return constructor.Invoke([.. constructor.GetParameters().Select(p => Value(p.ParameterType, p.Name!))]);
    }

    private static object Value(Type type, string name)
    {
        var target = Nullable.GetUnderlyingType(type) ?? type;
        var seed = name.Aggregate(17, (hash, c) => unchecked((hash * 31) + c)) & 0x7FFFFFF;
        return target switch
        {
            _ when target == typeof(Guid) => new Guid(seed, 1, 2, [3, 4, 5, 6, 7, 8, 9, 10]),
            _ when target == typeof(string) => name + "-value",
            _ when target == typeof(int) => seed % 1000,
            _ when target == typeof(bool) => true,
            _ when target == typeof(DateOnly) => new DateOnly(2026, 1, 1).AddDays(seed % 300),
            _ when target == typeof(DateTimeOffset) => new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero).AddMinutes(seed % 10000),
            _ => throw new NotSupportedException($"Add a sample value for {target.Name}."),
        };
    }

    private static string GoldenFolder() => Path.Combine(Root, "tests", "BpBastion.ArchitectureTests", "Golden");
}
