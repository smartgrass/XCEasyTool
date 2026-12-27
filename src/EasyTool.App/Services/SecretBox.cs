using System;
using System.Runtime.InteropServices;
using System.Text;

namespace EasyTool.App.Services;

/// <summary>用 Windows DPAPI（CurrentUser）保护本地小密钥，不落明文。</summary>
public static class SecretBox
{
    private const int CryptprotectUiForbidden = 0x1;

    public static string Protect(string plain)
    {
        if (string.IsNullOrEmpty(plain)) return string.Empty;

        var data = Encoding.UTF8.GetBytes(plain);
        var inBlob = new DataBlob();
        var outBlob = new DataBlob();

        try
        {
            inBlob.Data = Marshal.AllocHGlobal(data.Length);
            inBlob.DataLength = data.Length;
            Marshal.Copy(data, 0, inBlob.Data, data.Length);

            if (!CryptProtectData(ref inBlob, null, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero,
                    CryptprotectUiForbidden, ref outBlob))
            {
                return string.Empty;
            }

            var result = new byte[outBlob.DataLength];
            Marshal.Copy(outBlob.Data, result, 0, result.Length);
            return Convert.ToBase64String(result);
        }
        catch
        {
            return string.Empty;
        }
        finally
        {
            if (inBlob.Data != IntPtr.Zero) Marshal.FreeHGlobal(inBlob.Data);
            if (outBlob.Data != IntPtr.Zero) LocalFree(outBlob.Data);
        }
    }

    public static string Unprotect(string protectedBase64)
    {
        if (string.IsNullOrEmpty(protectedBase64)) return string.Empty;

        byte[] data;
        try
        {
            data = Convert.FromBase64String(protectedBase64);
        }
        catch
        {
            return string.Empty;
        }

        var inBlob = new DataBlob();
        var outBlob = new DataBlob();

        try
        {
            inBlob.Data = Marshal.AllocHGlobal(data.Length);
            inBlob.DataLength = data.Length;
            Marshal.Copy(data, 0, inBlob.Data, data.Length);

            if (!CryptUnprotectData(ref inBlob, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero,
                    CryptprotectUiForbidden, ref outBlob))
            {
                return string.Empty;
            }

            var result = new byte[outBlob.DataLength];
            Marshal.Copy(outBlob.Data, result, 0, result.Length);
            return Encoding.UTF8.GetString(result);
        }
        catch
        {
            return string.Empty;
        }
        finally
        {
            if (inBlob.Data != IntPtr.Zero) Marshal.FreeHGlobal(inBlob.Data);
            if (outBlob.Data != IntPtr.Zero) LocalFree(outBlob.Data);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int DataLength;
        public IntPtr Data;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(ref DataBlob pDataIn, string? description,
        IntPtr pOptionalEntropy, IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags, ref DataBlob pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(ref DataBlob pDataIn, IntPtr ppszDataDescr,
        IntPtr pOptionalEntropy, IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags, ref DataBlob pDataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr handle);
}
