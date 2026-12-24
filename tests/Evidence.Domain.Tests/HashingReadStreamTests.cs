using System.Security.Cryptography;
using Evidence.Application;

namespace Evidence.Domain.Tests;

public class HashingReadStreamTests
{
    [Fact]
    public async Task Hash_and_length_match_the_content_read_in_small_chunks()
    {
        var data = RandomNumberGenerator.GetBytes(100_000);
        await using var hashing = new HashingReadStream(new MemoryStream(data));

        var buffer = new byte[777];
        while (await hashing.ReadAsync(buffer, TestContext.Current.CancellationToken) > 0) { }

        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(data)), hashing.GetHash().Value);
        Assert.Equal(data.Length, hashing.BytesRead);
    }

    [Fact]
    public void Synchronous_reads_are_hashed_too()
    {
        var data = "evidence"u8.ToArray();
        using var hashing = new HashingReadStream(new MemoryStream(data));

        hashing.CopyTo(Stream.Null);

        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(data)), hashing.GetHash().Value);
    }

    [Fact]
    public void Empty_stream_hashes_to_the_well_known_empty_digest()
    {
        using var hashing = new HashingReadStream(Stream.Null);
        hashing.CopyTo(Stream.Null);

        Assert.Equal("e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855", hashing.GetHash().Value);
        Assert.Equal(0, hashing.BytesRead);
    }
}
