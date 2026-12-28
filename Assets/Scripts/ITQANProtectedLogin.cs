using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

internal static class ITQANProtectedLogin
{
    internal static string Fingerprint(string value)
    {
        using var hash = SHA256.Create();
        return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(value)))
            .Replace("-", "").ToLowerInvariant();
    }

    private static string Location(string origin) =>
        Path.Combine(Application.persistentDataPath, "ITQANAccounts", Fingerprint(origin) + ".bin");

    internal static string Read(string origin)
    {
        string file = Location(origin);
        if (!File.Exists(file)) return null;
        try
        {
            string prefix = origin + "\n";
            string decoded = Encoding.UTF8.GetString(Transform(File.ReadAllBytes(file), false));
            return decoded.StartsWith(prefix, StringComparison.Ordinal) ? decoded.Substring(prefix.Length) : null;
        }
        catch (Exception) { return null; }
    }

    internal static bool Save(string origin, string refresh)
    {
        try
        {
            string file = Location(origin);
            byte[] encrypted = Transform(Encoding.UTF8.GetBytes(origin + "\n" + refresh), true);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            string temporary = file + ".tmp";
            using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                stream.Write(encrypted, 0, encrypted.Length);
                stream.Flush(true);
            }
            if (File.Exists(file)) File.Replace(temporary, file, null);
            else File.Move(temporary, file);
            return true;
        }
        catch (Exception) { return false; }
    }

    internal static bool Clear(string origin)
    {
        try
        {
            File.Delete(Location(origin));
            File.Delete(Location(origin) + ".tmp");
            return true;
        }
        catch (Exception) { return false; }
    }

    private static byte[] Transform(byte[] value, bool protect)
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        using var vault = new AndroidJavaClass("org.itqan.auth.LoginVault");
        string transformed = vault.CallStatic<string>(protect ? "encrypt" : "decrypt", Convert.ToBase64String(value));
        return Convert.FromBase64String(transformed);
#elif UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
        var input = new Blob { Length = value.Length, Data = Marshal.AllocHGlobal(value.Length) };
        Blob output = default;
        try
        {
            Marshal.Copy(value, 0, input.Data, value.Length);
            bool success = protect
                ? CryptProtectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, out output)
                : CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, out output);
            if (!success) throw new CryptographicException("Windows could not unlock the ITQAN login.");
            var bytes = new byte[output.Length];
            Marshal.Copy(output.Data, bytes, 0, bytes.Length);
            return bytes;
        }
        finally
        {
            Array.Clear(value, 0, value.Length);
            Marshal.Copy(value, 0, input.Data, value.Length);
            Marshal.FreeHGlobal(input.Data);
            if (output.Data != IntPtr.Zero)
            {
                Marshal.Copy(new byte[output.Length], 0, output.Data, output.Length);
                LocalFree(output.Data);
            }
        }
#else
        throw new PlatformNotSupportedException();
#endif
    }

#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
    [StructLayout(LayoutKind.Sequential)]
    private struct Blob { internal int Length; internal IntPtr Data; }

    [DllImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(ref Blob input, IntPtr description,
        IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);

    [DllImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(ref Blob input, IntPtr description,
        IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr handle);
#endif
}
