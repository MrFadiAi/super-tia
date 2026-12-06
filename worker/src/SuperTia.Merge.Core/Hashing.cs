using System.Security.Cryptography;
using System.Text;

namespace SuperTia.Merge;

public static class Hashing
{
    public static string Sha256Hex(byte[] bytes)
    {
        using (var sha = SHA256.Create())
        {
            var hash = sha.ComputeHash(bytes);
            var text = new StringBuilder(hash.Length * 2);
            foreach (var b in hash) text.Append(b.ToString("x2"));
            return text.ToString();
        }
    }
}
