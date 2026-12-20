namespace BpBastion.Infrastructure.Reports.Storage;

/// <summary>Section "Reports:Storage": the local-volume report store (ADR 0023). Api and Worker must point at the same folder.</summary>
public sealed class ReportStorageOptions
{
    public const string SectionName = "Reports:Storage";

    /// <summary>Absolute folder that holds one sub-folder per user. Required outside Development.</summary>
    public string? RootPath { get; set; }

    /// <summary>Upper bound of one stored file (the PDF is the largest).</summary>
    public long MaxFileBytes { get; set; } = 20L * 1024 * 1024;

    /// <summary>Development default, outside the repository and shared by Api and Worker.</summary>
    public static string DevelopmentRoot { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BpBastion", "reports");

    public static ReportStorageOptions Load(Microsoft.Extensions.Configuration.IConfiguration configuration, bool isDevelopment)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var options = Microsoft.Extensions.Configuration.ConfigurationBinder.Get<ReportStorageOptions>(configuration.GetSection(SectionName))
            ?? new ReportStorageOptions();

        if (string.IsNullOrWhiteSpace(options.RootPath))
        {
            options.RootPath = isDevelopment
                ? DevelopmentRoot
                : throw new InvalidOperationException("Reports:Storage:RootPath must be set outside Development.");
        }

        if (!Path.IsPathFullyQualified(options.RootPath))
        {
            throw new InvalidOperationException("Reports:Storage:RootPath must be an absolute path.");
        }

        options.RootPath = Path.GetFullPath(options.RootPath);
        if (options.MaxFileBytes is < 1024 or > 200L * 1024 * 1024)
        {
            throw new InvalidOperationException("Reports:Storage:MaxFileBytes must be 1 KiB-200 MiB.");
        }

        return options;
    }
}
