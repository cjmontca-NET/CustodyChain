namespace Evidence.Api.Infrastructure;

public sealed class UploadOptions
{
    public const string SectionName = "Evidence:Upload";

    /// <summary>Maximum size of one upload request (default 500 MB).</summary>
    public long MaxFileSizeBytes { get; set; } = 500L * 1024 * 1024;
}
