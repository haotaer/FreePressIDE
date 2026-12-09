using System;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace FreePressIde.Fdcl
{
    /// <summary>可选许可证：到期时间 + 机器绑定 + 备注，编译时追加在 FDB1 末尾并单独 HMAC 签名。</summary>
    public sealed class FdclLicense
    {
        public DateTime? ExpiresUtc;
        public string MachineId = string.Empty;
        public string Note = string.Empty;

        public static FdclLicense ForCurrentMachine(DateTime? expiresUtc, string note)
        {
            return new FdclLicense { ExpiresUtc = expiresUtc, MachineId = FdclBinary.CurrentMachineId(), Note = note ?? string.Empty };
        }

        public bool IsExpired()
        {
            return ExpiresUtc.HasValue && DateTime.UtcNow > ExpiresUtc.Value.ToUniversalTime();
        }

        public bool MatchesMachine(string machineId)
        {
            return string.IsNullOrEmpty(MachineId)
                || string.Equals(MachineId, machineId, StringComparison.OrdinalIgnoreCase);
        }

        public string Describe()
        {
            string expiry = ExpiresUtc.HasValue ? ExpiresUtc.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm") : "永久";
            string machine = string.IsNullOrEmpty(MachineId) ? "不限机器" : "机器 " + MachineId;
            return expiry + " · " + machine + (string.IsNullOrEmpty(Note) ? string.Empty : " · " + Note);
        }
    }

    /// <summary>读取选项：密码、机器码、是否强制校验许可证。默认强制。</summary>
    public sealed class FdclReadOptions
    {
        public string Password = string.Empty;
        public string MachineId;
        public bool EnforceLicense = true;
    }

    /// <summary>
    /// Fdcl 二进制容器（FDB1）。
    ///
    /// 目的：把可读的 .fdcl JSON 编译成不可直接改的二进制文件，可选压缩与 AES-256 加密，
    /// 供 CAD 运行时直接读取，也便于把整个对话框塞进 LSP 源码里分发。
    ///
    /// 容器布局（小端）：
    ///   magic "FDB1" | version(1/2) | flags(bit0 加密, bit1 deflate) | kdf=1(PBKDF2-SHA256) | reserved
    ///   iterations | saltLen + salt | ivLen + iv | payloadLen | macLen | payload | mac
    ///   [可选许可证段：magic "FDL1" | flags | reserved | expiresTicks | machineLen + machine | noteLen + note | licMac]
    /// 加密时 MAC = HMAC-SHA256(HMAC key, 从 magic 到 payload 末尾)，先验 MAC 再解密，
    /// 密码错误与文件被改都能区分出来（不会把乱码当 JSON 解析）。
    /// 许可证段用同一 HMAC key 单独签名，绑定到期时间/机器；无密码不能签许可证。
    /// 密码来源：调用方传入；未传时读环境变量 FREEPRESS_FDCL_KEY。
    /// </summary>
    public static class FdclBinary
    {
        public const string Extension = ".fdb";
        public const string PasswordEnvironmentVariable = "FREEPRESS_FDCL_KEY";

        private static readonly byte[] Magic = { 0x46, 0x44, 0x42, 0x31 }; // FDB1
        private static readonly byte[] LicenseMagic = { 0x46, 0x44, 0x4C, 0x31 }; // FDL1

        private const byte Version = 1;
        private const byte VersionWithLicense = 2;
        private const byte FlagEncrypted = 1;
        private const byte FlagCompressed = 2;
        private const byte KdfPbkdf2Sha256 = 1;
        private const int DefaultIterations = 100000;

        /// <summary>这是不是 FDB1 二进制（只看前 4 字节）。</summary>
        public static bool IsBinary(byte[] data)
        {
            return data != null && data.Length >= 4
                && data[0] == Magic[0] && data[1] == Magic[1]
                && data[2] == Magic[2] && data[3] == Magic[3];
        }

        public static bool IsBinaryFile(string path)
        {
            try
            {
                if (!File.Exists(path)) return false;
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    byte[] head = new byte[4];
                    int read = fs.Read(head, 0, 4);
                    return read == 4 && IsBinary(head);
                }
            }
            catch
            {
                return false;
            }
        }

        /// <summary>环境变量里的密码（没有就返回空串）。</summary>
        public static string PasswordFromEnvironment()
        {
            try { return Environment.GetEnvironmentVariable(PasswordEnvironmentVariable) ?? string.Empty; }
            catch { return string.Empty; }
        }

        /// <summary>把 FDCL JSON 编译成二进制。password 为空 = 不加密；compress = Deflate。</summary>
        public static byte[] Compile(string json, string password, bool compress)
        {
            return Compile(json, password, compress, null);
        }

        /// <summary>带许可证编译：许可证段单独 HMAC 签名，必须同时提供密码。</summary>
        public static byte[] Compile(string json, string password, bool compress, FdclLicense license)
        {
            if (json == null) throw new ArgumentNullException(nameof(json));
            if (license != null && string.IsNullOrEmpty(password))
            {
                throw new ArgumentException("许可证需要密码签名，不能编译成未加密包。", nameof(password));
            }

            byte[] payload = Encoding.UTF8.GetBytes(json);
            if (compress)
            {
                payload = Deflate(payload);
            }

            bool encrypted = !string.IsNullOrEmpty(password);
            byte[] salt = Array.Empty<byte>();
            byte[] iv = Array.Empty<byte>();
            byte[] mac = Array.Empty<byte>();
            byte[] licenseSection = Array.Empty<byte>();
            byte[] macKey = null;
            int iterations = 0;

            if (encrypted)
            {
                iterations = DefaultIterations;
                salt = RandomBytes(16);
                iv = RandomBytes(16);
                byte[] key;
                DeriveKeys(password, salt, iterations, out key, out macKey);
                payload = AesEncrypt(payload, key, iv);
                mac = ComputeMac(macKey, BuildHeader(encrypted, compress, iterations, salt, iv, payload.Length, 32,
                    license != null ? VersionWithLicense : Version), payload);
                if (license != null)
                {
                    licenseSection = BuildLicenseSection(license, macKey);
                }
            }

            byte version = license != null ? VersionWithLicense : Version;
            byte[] header = BuildHeader(encrypted, compress, iterations, salt, iv, payload.Length, mac.Length, version);
            byte[] result = new byte[header.Length + payload.Length + mac.Length + licenseSection.Length];
            Buffer.BlockCopy(header, 0, result, 0, header.Length);
            Buffer.BlockCopy(payload, 0, result, header.Length, payload.Length);
            if (mac.Length > 0)
            {
                Buffer.BlockCopy(mac, 0, result, header.Length + payload.Length, mac.Length);
            }
            if (licenseSection.Length > 0)
            {
                Buffer.BlockCopy(licenseSection, 0, result, header.Length + payload.Length + mac.Length, licenseSection.Length);
            }
            return result;
        }

        /// <summary>读取二进制 FDCL，返回 JSON 文本。</summary>
        public static bool TryRead(byte[] data, string password, out string json, out string error)
        {
            FdclLicense license;
            return TryRead(data, new FdclReadOptions { Password = password }, out json, out license, out error);
        }

        public static bool TryRead(byte[] data, string password, out string json, out FdclLicense license, out string error)
        {
            return TryRead(data, new FdclReadOptions { Password = password }, out json, out license, out error);
        }

        /// <summary>读取并校验许可证（默认强制），返回许可证信息便于 UI 显示。</summary>
        public static bool TryRead(byte[] data, FdclReadOptions options, out string json, out FdclLicense license, out string error)
        {
            json = null;
            license = null;
            error = null;
            options = options ?? new FdclReadOptions();
            string password = options.Password ?? string.Empty;
            if (!IsBinary(data))
            {
                error = "不是 FDB1 二进制 FDCL（文件头应为 FDB1）";
                return false;
            }

            try
            {
                using (var ms = new MemoryStream(data, false))
                using (var br = new BinaryReader(ms, Encoding.UTF8))
                {
                    byte[] magic = br.ReadBytes(4);
                    if (!IsBinary(magic)) { error = "文件头损坏"; return false; }
                    byte version = br.ReadByte();
                    if (version != Version && version != VersionWithLicense)
                    {
                        error = "不支持的 FDCL 二进制版本：" + version;
                        return false;
                    }
                    byte flags = br.ReadByte();
                    byte kdf = br.ReadByte();
                    br.ReadByte(); // reserved
                    int iterations = br.ReadInt32();
                    int saltLen = br.ReadInt32();
                    if (saltLen < 0 || saltLen > 1024) { error = "salt 长度非法"; return false; }
                    byte[] salt = br.ReadBytes(saltLen);
                    int ivLen = br.ReadInt32();
                    if (ivLen < 0 || ivLen > 1024) { error = "iv 长度非法"; return false; }
                    byte[] iv = br.ReadBytes(ivLen);
                    int payloadLen = br.ReadInt32();
                    if (payloadLen < 0 || payloadLen > data.Length) { error = "数据长度非法"; return false; }
                    int macLen = br.ReadInt32();
                    if (macLen < 0 || macLen > 1024) { error = "MAC 长度非法"; return false; }
                    int payloadStart = (int)ms.Position;
                    if (payloadStart + payloadLen + macLen > data.Length)
                    {
                        error = "文件被截断（声明 " + payloadLen + " 字节，实际不足）";
                        return false;
                    }
                    byte[] payload = br.ReadBytes(payloadLen);
                    byte[] mac = br.ReadBytes(macLen);

                    bool encrypted = (flags & FlagEncrypted) != 0;
                    bool compressed = (flags & FlagCompressed) != 0;
                    byte[] macKey = null;

                    if (encrypted)
                    {
                        if (string.IsNullOrEmpty(password)) password = PasswordFromEnvironment();
                        if (string.IsNullOrEmpty(password))
                        {
                            error = "该 FDCL 已加密，请设置环境变量 " + PasswordEnvironmentVariable + " 或输入密码。";
                            return false;
                        }
                        if (kdf != KdfPbkdf2Sha256 || saltLen != 16 || ivLen != 16 || macLen != 32)
                        {
                            error = "加密头不完整或使用了不支持的 KDF。";
                            return false;
                        }
                        byte[] key;
                        DeriveKeys(password, salt, iterations <= 0 ? DefaultIterations : iterations, out key, out macKey);

                        int macOffset = payloadStart + payloadLen;
                        byte[] macInput = new byte[macOffset];
                        Buffer.BlockCopy(data, 0, macInput, 0, macOffset);
                        byte[] expected = ComputeMac(macKey, macInput, null);
                        if (!FixedTimeEquals(expected, mac))
                        {
                            error = "密码错误或文件已损坏（HMAC 校验失败）。";
                            return false;
                        }
                        payload = AesDecrypt(payload, key, iv);
                    }

                    // 许可证段（可选，位于主 MAC 之后）
                    if (ms.Position < data.Length)
                    {
                        if (version < VersionWithLicense)
                        {
                            error = "FDB1 版本 " + version + " 不应带许可证段，文件可能被拼接。";
                            return false;
                        }
                        byte[] rest = br.ReadBytes((int)(data.Length - ms.Position));
                        string licenseError;
                        license = ParseLicenseSection(rest, macKey, out licenseError);
                        if (!string.IsNullOrEmpty(licenseError))
                        {
                            error = licenseError;
                            return false;
                        }
                    }
                    else if (version >= VersionWithLicense)
                    {
                        error = "FDB1 声明了许可证段但文件里没有，可能被截断。";
                        return false;
                    }

                    if (compressed)
                    {
                        payload = Inflate(payload);
                    }

                    json = new UTF8Encoding(false, true).GetString(payload);

                    if (license != null && options.EnforceLicense)
                    {
                        if (license.IsExpired())
                        {
                            error = "FDCL 许可证已过期（" + license.ExpiresUtc.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm") + "）。";
                            return false;
                        }
                        string machine = string.IsNullOrEmpty(options.MachineId) ? CurrentMachineId() : options.MachineId;
                        if (!license.MatchesMachine(machine))
                        {
                            error = "FDCL 许可证绑定了另一台机器（" + license.MachineId + "），当前机器 " + machine + "。";
                            return false;
                        }
                    }
                    return true;
                }
            }
            catch (CryptographicException)
            {
                error = "解密失败：密码错误或文件已损坏。";
                return false;
            }
            catch (Exception ex)
            {
                error = "读取 FDCL 二进制失败：" + ex.Message;
                return false;
            }
        }

        public static bool TryReadFile(string path, string password, out string json, out string error)
        {
            FdclLicense license;
            return TryReadFile(path, new FdclReadOptions { Password = password }, out json, out license, out error);
        }

        public static bool TryReadFile(string path, FdclReadOptions options, out string json, out FdclLicense license, out string error)
        {
            json = null;
            license = null;
            error = null;
            try
            {
                if (!File.Exists(path))
                {
                    error = "文件不存在：" + path;
                    return false;
                }
                return TryRead(File.ReadAllBytes(path), options, out json, out license, out error);
            }
            catch (Exception ex)
            {
                error = "读取文件失败：" + ex.Message;
                return false;
            }
        }

        /// <summary>把 .fdcl 文本编译为 .fdb。</summary>
        public static string CompileFile(string inputPath, string outputPath, string password, bool compress)
        {
            if (!File.Exists(inputPath)) return "源文件不存在：" + inputPath;
            string json = File.ReadAllText(inputPath, Encoding.UTF8);
            if (json.TrimStart().StartsWith("<", StringComparison.Ordinal))
            {
                return "这是 XML/DCL 文本，不是 Fdcl JSON；请先在设计器里另存为 .fdcl。";
            }
            byte[] data = Compile(json, password, compress);
            string dir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllBytes(outputPath, data);
            return null;
        }

        /// <summary>二进制头信息，供 UI 提示（版本/加密/压缩/原始长度）。</summary>
        public static string Describe(byte[] data)
        {
            if (!IsBinary(data)) return "不是 FDB1 二进制 FDCL";
            try
            {
                using (var ms = new MemoryStream(data, false))
                using (var br = new BinaryReader(ms))
                {
                    br.ReadBytes(4);
                    int version = br.ReadByte();
                    int flags = br.ReadByte();
                    int kdf = br.ReadByte();
                    br.ReadByte();
                    int iterations = br.ReadInt32();
                    int saltLen = br.ReadInt32();
                    br.ReadBytes(Math.Max(0, saltLen));
                    int ivLen = br.ReadInt32();
                    br.ReadBytes(Math.Max(0, ivLen));
                    int payloadLen = br.ReadInt32();
                    int macLen = br.ReadInt32();
                    return string.Format("FDB{0} · {1} · {2} · 数据 {3} 字节{4}",
                        version,
                        (flags & FlagEncrypted) != 0 ? "已加密" : "未加密",
                        (flags & FlagCompressed) != 0 ? "已压缩" : "未压缩",
                        payloadLen,
                        macLen > 0 ? "（含 HMAC）" : string.Empty);
                }
            }
            catch
            {
                return "FDB1 二进制（头部无法解析）";
            }
        }

        // ── 内部实现 ───────────────────────────────────────────────

        private static byte[] BuildLicenseSection(FdclLicense license, byte[] macKey)
        {
            byte[] machine = Encoding.UTF8.GetBytes(license.MachineId ?? string.Empty);
            byte[] note = Encoding.UTF8.GetBytes(license.Note ?? string.Empty);
            long ticks = license.ExpiresUtc.HasValue ? license.ExpiresUtc.Value.ToUniversalTime().Ticks : 0L;
            using (var ms = new MemoryStream())
            using (var bw = new BinaryWriter(ms))
            {
                bw.Write(LicenseMagic);
                bw.Write((byte)(license.ExpiresUtc.HasValue ? 1 : 0));
                bw.Write((byte)0);
                bw.Write((byte)0);
                bw.Write((byte)0);
                bw.Write(ticks);
                bw.Write(machine.Length);
                bw.Write(machine);
                bw.Write(note.Length);
                bw.Write(note);
                bw.Flush();
                byte[] body = ms.ToArray();
                byte[] mac = ComputeMac(macKey, body, null);
                byte[] result = new byte[body.Length + mac.Length];
                Buffer.BlockCopy(body, 0, result, 0, body.Length);
                Buffer.BlockCopy(mac, 0, result, body.Length, mac.Length);
                return result;
            }
        }

        private static FdclLicense ParseLicenseSection(byte[] section, byte[] macKey, out string error)
        {
            error = null;
            if (section == null || section.Length < 4 + 4 + 8 + 4 + 4 + 32)
            {
                error = "许可证段太短，文件可能被截断。";
                return null;
            }
            if (macKey == null)
            {
                error = "许可证段存在但容器未加密，无法验证签名。";
                return null;
            }
            try
            {
                using (var ms = new MemoryStream(section, false))
                using (var br = new BinaryReader(ms, Encoding.UTF8))
                {
                    byte[] magic = br.ReadBytes(4);
                    if (magic.Length != 4 || magic[0] != LicenseMagic[0] || magic[1] != LicenseMagic[1]
                        || magic[2] != LicenseMagic[2] || magic[3] != LicenseMagic[3])
                    {
                        error = "许可证段标识损坏（应为 FDL1）。";
                        return null;
                    }
                    int flags = br.ReadByte();
                    br.ReadBytes(3);
                    long ticks = br.ReadInt64();
                    int machineLen = br.ReadInt32();
                    if (machineLen < 0 || machineLen > 4096) { error = "许可证机器码长度非法。"; return null; }
                    string machine = Encoding.UTF8.GetString(br.ReadBytes(machineLen));
                    int noteLen = br.ReadInt32();
                    if (noteLen < 0 || noteLen > 8192) { error = "许可证备注长度非法。"; return null; }
                    string note = Encoding.UTF8.GetString(br.ReadBytes(noteLen));
                    int bodyLen = (int)ms.Position;
                    if (bodyLen + 32 != section.Length)
                    {
                        error = "许可证段长度与签名不匹配。";
                        return null;
                    }
                    byte[] body = new byte[bodyLen];
                    Buffer.BlockCopy(section, 0, body, 0, bodyLen);
                    byte[] mac = new byte[32];
                    Buffer.BlockCopy(section, bodyLen, mac, 0, 32);
                    byte[] expected = ComputeMac(macKey, body, null);
                    if (!FixedTimeEquals(expected, mac))
                    {
                        error = "许可证签名校验失败（文件被改或密码不对）。";
                        return null;
                    }
                    return new FdclLicense
                    {
                        ExpiresUtc = (flags & 1) != 0 && ticks > 0 ? new DateTime(ticks, DateTimeKind.Utc) : (DateTime?)null,
                        MachineId = machine,
                        Note = note
                    };
                }
            }
            catch (Exception ex)
            {
                error = "解析许可证失败：" + ex.Message;
                return null;
            }
        }

        private static string _cachedMachineId;

        /// <summary>当前机器码：机器名 + OS 版本 + 系统盘卷序列号，SHA256 取前 16 位。</summary>
        public static string CurrentMachineId()
        {
            if (!string.IsNullOrEmpty(_cachedMachineId)) return _cachedMachineId;
            string seed;
            try
            {
                uint serial = 0;
                string root = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
                var volume = new StringBuilder(64);
                var fs = new StringBuilder(64);
                uint maxLen, flags;
                if (GetVolumeInformation(root, volume, volume.Capacity, out serial, out maxLen, out flags,
                        fs, fs.Capacity))
                {
                    seed = Environment.MachineName + "|" + Environment.OSVersion.VersionString + "|" + serial;
                }
                else
                {
                    seed = Environment.MachineName + "|" + Environment.OSVersion.VersionString;
                }
            }
            catch
            {
                seed = Environment.MachineName + "|" + Environment.OSVersion.VersionString;
            }
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(seed));
                StringBuilder sb = new StringBuilder(16);
                for (int i = 0; i < 8; i++) sb.Append(hash[i].ToString("X2"));
                _cachedMachineId = sb.ToString();
                return _cachedMachineId;
            }
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
        private static extern bool GetVolumeInformation(string rootPathName, StringBuilder volumeNameBuffer,
            int volumeNameSize, out uint volumeSerialNumber, out uint maximumComponentLength,
            out uint fileSystemFlags, StringBuilder fileSystemNameBuffer, int fileSystemNameSize);

        private static byte[] BuildHeader(bool encrypted, bool compressed, int iterations,
            byte[] salt, byte[] iv, int payloadLen, int macLen, byte version = Version)
        {
            using (var ms = new MemoryStream())
            using (var bw = new BinaryWriter(ms))
            {
                bw.Write(Magic);
                bw.Write(version);
                byte flags = 0;
                if (encrypted) flags |= FlagEncrypted;
                if (compressed) flags |= FlagCompressed;
                bw.Write(flags);
                bw.Write(encrypted ? KdfPbkdf2Sha256 : (byte)0);
                bw.Write((byte)0);
                bw.Write(encrypted ? iterations : 0);
                bw.Write(salt?.Length ?? 0);
                if (salt != null && salt.Length > 0) bw.Write(salt);
                bw.Write(iv?.Length ?? 0);
                if (iv != null && iv.Length > 0) bw.Write(iv);
                bw.Write(payloadLen);
                bw.Write(macLen);
                bw.Flush();
                return ms.ToArray();
            }
        }

        private static void DeriveKeys(string password, byte[] salt, int iterations,
            out byte[] key, out byte[] macKey)
        {
            using (var kdf = new Rfc2898DeriveBytes(password, salt, iterations, HashAlgorithmName.SHA256))
            {
                key = kdf.GetBytes(32);
                macKey = kdf.GetBytes(32);
            }
        }

        private static byte[] AesEncrypt(byte[] data, byte[] key, byte[] iv)
        {
            using (Aes aes = Aes.Create())
            {
                aes.KeySize = 256;
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.PKCS7;
                aes.Key = key;
                aes.IV = iv;
                using (ICryptoTransform enc = aes.CreateEncryptor())
                {
                    return enc.TransformFinalBlock(data, 0, data.Length);
                }
            }
        }

        private static byte[] AesDecrypt(byte[] data, byte[] key, byte[] iv)
        {
            using (Aes aes = Aes.Create())
            {
                aes.KeySize = 256;
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.PKCS7;
                aes.Key = key;
                aes.IV = iv;
                using (ICryptoTransform dec = aes.CreateDecryptor())
                {
                    return dec.TransformFinalBlock(data, 0, data.Length);
                }
            }
        }

        private static byte[] ComputeMac(byte[] macKey, byte[] header, byte[] payload)
        {
            using (var hmac = new HMACSHA256(macKey))
            {
                hmac.TransformBlock(header, 0, header.Length, null, 0);
                if (payload != null && payload.Length > 0)
                {
                    hmac.TransformFinalBlock(payload, 0, payload.Length);
                }
                else
                {
                    hmac.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                }
                return hmac.Hash;
            }
        }

        private static bool FixedTimeEquals(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            int diff = 0;
            for (int i = 0; i < a.Length; i++) diff |= a[i] ^ b[i];
            return diff == 0;
        }

        private static byte[] RandomBytes(int count)
        {
            byte[] bytes = new byte[count];
            using (RandomNumberGenerator rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(bytes);
            }
            return bytes;
        }

        private static byte[] Deflate(byte[] data)
        {
            using (var output = new MemoryStream())
            {
                using (var ds = new DeflateStream(output, CompressionLevel.Optimal, true))
                {
                    ds.Write(data, 0, data.Length);
                }
                return output.ToArray();
            }
        }

        private static byte[] Inflate(byte[] data)
        {
            using (var input = new MemoryStream(data, false))
            using (var ds = new DeflateStream(input, CompressionMode.Decompress))
            using (var output = new MemoryStream())
            {
                byte[] buffer = new byte[8192];
                int read;
                while ((read = ds.Read(buffer, 0, buffer.Length)) > 0)
                {
                    output.Write(buffer, 0, read);
                    if (output.Length > 64L * 1024 * 1024) throw new InvalidDataException("解压后超过 64MB，疑似压缩炸弹。");
                }
                return output.ToArray();
            }
        }
    }
}
