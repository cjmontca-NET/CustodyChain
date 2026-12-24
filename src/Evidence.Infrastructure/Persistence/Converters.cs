using Evidence.Domain;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Evidence.Infrastructure.Persistence;

public sealed class Sha256HashConverter()
    : ValueConverter<Sha256Hash, string>(h => h.Value, s => Sha256Hash.Parse(s));

public sealed class CaseFileReferenceConverter()
    : ValueConverter<CaseFileReference, string>(r => r.Value, s => CaseFileReference.Parse(s));
