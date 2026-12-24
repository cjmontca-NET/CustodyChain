namespace Evidence.Application;

public static class ContainerNaming
{
    /// <summary>Azure container names must be lowercase, 3-63 chars: <c>case-{guid:N}</c> always fits.</summary>
    public static string For(Guid caseFileId) => $"case-{caseFileId:N}";
}
