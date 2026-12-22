namespace BpBastion.Api.Security;

/// <summary><c>Hosting:DemoNotice</c>: the web app tells visitors not to enter real data (ADR 0039, ADR 0041).</summary>
internal sealed record DemoOptions(bool NoticeShown)
{
    public const string NoticeKey = "Hosting:DemoNotice";

    public static DemoOptions Load(IConfiguration configuration) => new(configuration.GetValue(NoticeKey, false));
}
