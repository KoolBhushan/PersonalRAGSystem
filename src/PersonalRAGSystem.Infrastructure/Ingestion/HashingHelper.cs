using System.Security.Cryptography;

namespace PersonalRAGSystem.Infrastructure.Ingestion;

internal static class HashingHelper
{
    public static async Task<string> ComputeFileSha256Async(string filePath, CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(filePath);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken);
        return Convert.ToHexString(hash);
    }
}
