using System.Diagnostics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using SdzDiskHelm.Core.Changes;

namespace SdzDiskHelm.Windows.Startup;

/// <summary>
/// 读取可执行文件的签名状态与发布者信息。
/// </summary>
/// <remarks>
/// 签名语义（重要）：
/// <list type="bullet">
/// <item>本读取器只认内嵌 Authenticode 签名（embedded signature），不检测目录签名（catalog），
/// 因此 <see cref="SignatureState.Unsigned"/> 的准确含义是“未检测到内嵌签名”，
/// 并不等于“该文件一定没有签名”——它仍可能被 catalog 覆盖。</item>
/// <item>文件被独占锁、权限不足、解析失败等 IO 或未知失败一律返回
/// <see cref="SignatureState.Unknown"/>，绝不当作“无签名”处理。</item>
/// <item><see cref="ReadPublisher(string?)"/> 返回的是文件版本信息中的 CompanyName，
/// 该字段可被任意伪造，不是签名证据，不能单独用于安全判定。</item>
/// </list>
/// </remarks>
public sealed class FileTrustReader
{
    /// <summary>CRYPT_E_NOT_FOUND：文件中确实没有内嵌签名。</summary>
    private const int CryptENotFound = unchecked((int)0x80092009);

    /// <summary>
    /// 读取文件的内嵌 Authenticode 签名状态。
    /// 入参为空、路径不存在或为目录时返回 <see cref="SignatureState.Unknown"/>；
    /// 无内嵌签名（CRYPT_E_NOT_FOUND）返回 <see cref="SignatureState.Unsigned"/>；
    /// 能取出证书时返回 <see cref="SignatureState.SignedUntrusted"/>（不校验信任链）；
    /// 其余异常（含 IO/权限失败与其它 Win32 错误码）返回 <see cref="SignatureState.Unknown"/>。
    /// </summary>
    public SignatureState Read(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return SignatureState.Unknown;
        }

        try
        {
#pragma warning disable SYSLIB0057
            using var certificate = X509Certificate.CreateFromSignedFile(path);
#pragma warning restore SYSLIB0057
            return SignatureState.SignedUntrusted;
        }
        catch (CryptographicException ex) when (ex.HResult == CryptENotFound)
        {
            return SignatureState.Unsigned;
        }
        catch (CryptographicException)
        {
            return SignatureState.Unknown;
        }
        catch (IOException)
        {
            return SignatureState.Unknown;
        }
        catch (UnauthorizedAccessException)
        {
            return SignatureState.Unknown;
        }
    }

    /// <summary>
    /// 读取文件版本信息中的发布者（CompanyName）。
    /// 该值来自文件版本资源，可被伪造，不是签名证据，不能单独用于安全判定；
    /// 文件不存在、不可读或无该字段时返回空串。
    /// </summary>
    public string ReadPublisher(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return "";
        }

        try
        {
            return FileVersionInfo.GetVersionInfo(path).CompanyName?.Trim() ?? "";
        }
        catch (Exception)
        {
            return "";
        }
    }
}
