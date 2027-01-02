using System.Runtime.InteropServices;
using System.Text;

namespace LunarCookies.Core;

/// <summary>
/// Encrypts local secrets (such as provider API keys) under the current Windows user
/// account via DPAPI (CryptProtectData / CryptUnprotectData) without extra NuGet dependencies.
/// Non-Windows test hosts pass values through unchanged when protecting and reject unreadable
/// DPAPI blobs when unprotecting.
/// </summary>
internal static class SecretProtection
{
    internal const string Prefix = "dpapi:v1:";
    private const uint CryptProtectUiForbidden = 0x1;

    public static string Protect(string? value, string purpose)
    {
        if (string.IsNullOrEmpty(value))
            return "";
        if (value.StartsWith(Prefix, StringComparison.Ordinal))
            return value;
        if (!OperatingSystem.IsWindows())
            return value;

        byte[] plainBytes = Encoding.UTF8.GetBytes(value);
        byte[] entropyBytes = Encoding.UTF8.GetBytes("LunarCookies." + purpose);
        if (!TryCryptProtect(plainBytes, entropyBytes, out byte[] cipherBytes))
            throw new IOException("Unable to protect secret with Windows DPAPI.");
        return Prefix + Convert.ToBase64String(cipherBytes);
    }

    public static string Unprotect(string? value, string purpose)
    {
        if (string.IsNullOrEmpty(value))
            return "";
        if (!value.StartsWith(Prefix, StringComparison.Ordinal))
            return value;
        if (!OperatingSystem.IsWindows())
            return "";

        try
        {
            byte[] cipherBytes = Convert.FromBase64String(value[Prefix.Length..]);
            byte[] entropyBytes = Encoding.UTF8.GetBytes("LunarCookies." + purpose);
            if (!TryCryptUnprotect(cipherBytes, entropyBytes, out byte[] plainBytes))
                return "";
            return Encoding.UTF8.GetString(plainBytes);
        }
        catch
        {
            return "";
        }
    }

    private static bool TryCryptProtect(byte[] plainBytes, byte[] entropyBytes, out byte[] cipherBytes)
    {
        cipherBytes = Array.Empty<byte>();
        var dataIn = default(DataBlob);
        var entropy = default(DataBlob);
        var dataOut = default(DataBlob);
        try
        {
            dataIn = AllocBlob(plainBytes);
            entropy = AllocBlob(entropyBytes);
            if (!CryptProtectData(ref dataIn, null, ref entropy, IntPtr.Zero, IntPtr.Zero,
                    CryptProtectUiForbidden, out dataOut))
            {
                return false;
            }
            cipherBytes = ReadBlob(dataOut);
            return true;
        }
        finally
        {
            FreeHGlobalBlob(dataIn);
            FreeHGlobalBlob(entropy);
            if (dataOut.Data != IntPtr.Zero)
                LocalFree(dataOut.Data);
        }
    }

    private static bool TryCryptUnprotect(byte[] cipherBytes, byte[] entropyBytes, out byte[] plainBytes)
    {
        plainBytes = Array.Empty<byte>();
        var dataIn = default(DataBlob);
        var entropy = default(DataBlob);
        var dataOut = default(DataBlob);
        try
        {
            dataIn = AllocBlob(cipherBytes);
            entropy = AllocBlob(entropyBytes);
            if (!CryptUnprotectData(ref dataIn, IntPtr.Zero, ref entropy, IntPtr.Zero, IntPtr.Zero,
                    CryptProtectUiForbidden, out dataOut))
            {
                return false;
            }
            plainBytes = ReadBlob(dataOut);
            return true;
        }
        finally
        {
            FreeHGlobalBlob(dataIn);
            FreeHGlobalBlob(entropy);
            if (dataOut.Data != IntPtr.Zero)
                LocalFree(dataOut.Data);
        }
    }

    private static DataBlob AllocBlob(byte[] bytes)
    {
        if (bytes.Length == 0)
            return new DataBlob { Size = 0, Data = IntPtr.Zero };
        IntPtr ptr = Marshal.AllocHGlobal(bytes.Length);
        Marshal.Copy(bytes, 0, ptr, bytes.Length);
        return new DataBlob { Size = bytes.Length, Data = ptr };
    }

    private static byte[] ReadBlob(DataBlob blob)
    {
        if (blob.Size <= 0 || blob.Data == IntPtr.Zero)
            return Array.Empty<byte>();
        byte[] result = new byte[blob.Size];
        Marshal.Copy(blob.Data, result, 0, blob.Size);
        return result;
    }

    private static void FreeHGlobalBlob(DataBlob blob)
    {
        if (blob.Data != IntPtr.Zero)
            Marshal.FreeHGlobal(blob.Data);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int Size;
        public IntPtr Data;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(
        ref DataBlob pDataIn,
        string? szDataDescr,
        ref DataBlob pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        uint dwFlags,
        out DataBlob pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(
        ref DataBlob pDataIn,
        IntPtr ppszDataDescr,
        ref DataBlob pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        uint dwFlags,
        out DataBlob pDataOut);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LocalFree(IntPtr hMem);
}
