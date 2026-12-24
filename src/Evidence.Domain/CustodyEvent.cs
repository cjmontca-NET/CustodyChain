using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Evidence.Domain;

/// <summary>
/// One entry of the append-only, hash-chained custody log (business rule 7: never updated or deleted).
/// <para>
/// <c>Hash = SHA-256(canonical JSON of all fields except Hash, including PreviousHash)</c>, so altering any
/// past event breaks every following hash. The canonical form is documented in <c>docs/custody-log.md</c>.
/// </para>
/// An event is created as a draft; <see cref="Chain"/> assigns its position when it is persisted.
/// </summary>
public sealed class CustodyEvent
{
    private CustodyEvent() { } // EF Core

    public long Sequence { get; private set; }
    public Guid Id { get; private set; }
    public Guid CaseFileId { get; private set; }

    /// <summary>Null for case-level events such as <see cref="CustodyAction.Sealed"/>.</summary>
    public Guid? EvidenceItemId { get; private set; }

    public string Actor { get; private set; } = string.Empty;
    public CustodyAction Action { get; private set; }
    public DateTimeOffset OccurredAt { get; private set; }

    /// <summary>Canonical (compact, keys sorted) JSON object with string values. Stored as text, never jsonb.</summary>
    public string DetailsJson { get; private set; } = "{}";

    public Sha256Hash PreviousHash { get; private set; }
    public Sha256Hash Hash { get; private set; }

    public bool IsChained => Sequence > 0;

    public static CustodyEvent Draft(
        Guid caseFileId,
        Guid? evidenceItemId,
        string actor,
        CustodyAction action,
        DateTimeOffset occurredAt,
        IReadOnlyDictionary<string, string>? details = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actor);

        return new CustodyEvent
        {
            Id = Guid.NewGuid(),
            CaseFileId = caseFileId,
            EvidenceItemId = evidenceItemId,
            Actor = actor,
            Action = action,
            OccurredAt = TruncateToMicroseconds(occurredAt),
            DetailsJson = CanonicalDetails(details),
        };
    }

    /// <summary>Places the event after <paramref name="previous"/> (null = first event) and seals its hash.</summary>
    public void Chain(CustodyEvent? previous)
    {
        if (IsChained)
        {
            throw new InvalidOperationException("A custody event can only be chained once.");
        }

        Sequence = previous is null ? 1 : previous.Sequence + 1;
        PreviousHash = previous?.Hash ?? Sha256Hash.Zero;
        Hash = ComputeHash();
    }

    public Sha256Hash ComputeHash() => Sha256Hash.FromBytes(SHA256.HashData(ToCanonicalBytes()));

    public IReadOnlyDictionary<string, string> GetDetails() =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(DetailsJson) ?? [];

    /// <summary>
    /// Canonical JSON (see <c>docs/custody-log.md</c>): compact, UTF-8, keys in ascending ordinal order,
    /// integers only, timestamp as UTC with exactly six fractional digits. Strings escape only <c>"</c>,
    /// <c>\</c> and control characters, so any language can reproduce the exact bytes.
    /// </summary>
    public byte[] ToCanonicalBytes()
    {
        var json = new StringBuilder(256);
        json.Append("{\"action\":");
        AppendString(json, Action.ToString());
        json.Append(",\"actor\":");
        AppendString(json, Actor);
        json.Append(",\"caseFileId\":");
        AppendString(json, CaseFileId.ToString("D"));
        json.Append(",\"details\":").Append(DetailsJson);
        json.Append(",\"evidenceItemId\":");
        if (EvidenceItemId is { } itemId)
        {
            AppendString(json, itemId.ToString("D"));
        }
        else
        {
            json.Append("null");
        }

        json.Append(",\"id\":");
        AppendString(json, Id.ToString("D"));
        json.Append(",\"occurredAt\":");
        AppendString(json, OccurredAt.UtcDateTime.ToString(TimestampFormat, CultureInfo.InvariantCulture));
        json.Append(",\"previousHash\":");
        AppendString(json, PreviousHash.Value);
        json.Append(",\"sequence\":").Append(Sequence.ToString(CultureInfo.InvariantCulture));
        json.Append('}');
        return Encoding.UTF8.GetBytes(json.ToString());
    }

    private const string TimestampFormat = "yyyy-MM-dd'T'HH:mm:ss.ffffff'Z'";

    // PostgreSQL timestamptz keeps microseconds: truncating up front keeps the hash stable across a DB round trip.
    private static DateTimeOffset TruncateToMicroseconds(DateTimeOffset value)
    {
        var utc = value.UtcDateTime;
        return new DateTimeOffset(utc.Ticks - (utc.Ticks % 10), TimeSpan.Zero);
    }

    private static string CanonicalDetails(IReadOnlyDictionary<string, string>? details)
    {
        var json = new StringBuilder("{");
        var first = true;
        foreach (var (key, value) in (details ?? new Dictionary<string, string>())
                     .OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            if (!first)
            {
                json.Append(',');
            }

            first = false;
            AppendString(json, key);
            json.Append(':');
            AppendString(json, value);
        }

        return json.Append('}').ToString();
    }

    /// <summary>
    /// JSON string with the minimal escaping of RFC 8785: <c>\"</c>, <c>\\</c>, <c>\b \f \n \r \t</c> and
    /// lowercase <c>\u00xx</c> for the remaining control characters. Everything else is written as is.
    /// </summary>
    private static void AppendString(StringBuilder json, string value)
    {
        json.Append('"');
        foreach (var c in value)
        {
            switch (c)
            {
                case '"': json.Append("\\\""); break;
                case '\\': json.Append("\\\\"); break;
                case '\b': json.Append("\\b"); break;
                case '\f': json.Append("\\f"); break;
                case '\n': json.Append("\\n"); break;
                case '\r': json.Append("\\r"); break;
                case '\t': json.Append("\\t"); break;
                case < ' ': json.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture)); break;
                default: json.Append(c); break;
            }
        }

        json.Append('"');
    }
}
