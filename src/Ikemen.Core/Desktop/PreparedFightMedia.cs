// Ikemen GO v1.0.0 fightscreen.go loadFightScreen prepares authored shared HUD media before the roster.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;

namespace Ikemen.Core;

/// <summary>Boot-decoded fight media, reused only if the consumer's current asset bytes still match.</summary>
internal sealed class PreparedFightMedia
{
    private sealed record Entry(byte[] Digest, object Media);
    private readonly Dictionary<(Type Type, string Path, string Variant), Entry> entries = new();

    internal T Prepare<T>(string root, string path, byte[] bytes, Func<byte[], T> decode, string variant = "") where T : class
    {
        var key = (typeof(T), KeyPath(root, path), variant);
        var digest = SHA256.HashData(bytes);
        lock (entries)
        {
            if (entries.TryGetValue(key, out var existing) && existing.Digest.AsSpan().SequenceEqual(digest))
                return (T)existing.Media;
            T decoded = decode(bytes);
            entries[key] = new(digest, decoded);
            return decoded;
        }
    }

    internal T Read<T>(string root, string path, byte[] bytes, Func<byte[], T> decode, string variant = "") where T : class
    {
        Entry? entry;
        lock (entries)
            entries.TryGetValue((typeof(T), KeyPath(root, path), variant), out entry);
        // Match loaders still resolve/read the current bytes and hash them in their normal transaction.
        // A content edit re-decodes fresh bytes rather than substituting the boot snapshot.
        if (entry is not null && entry.Digest.AsSpan().SequenceEqual(SHA256.HashData(bytes)))
            return (T)entry.Media;
        return decode(bytes);
    }

    internal bool Contains<T>(string root, string path, string variant) where T : class
    {
        lock (entries) return entries.ContainsKey((typeof(T), KeyPath(root, path), variant));
    }

    private static string KeyPath(string root, string logicalPath) =>
        Path.GetFullPath(logicalPath, Path.GetFullPath(root)).Replace('\\', '/');
}
