using System;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

// The caller obtains the user's consent to the NVIDIA CUDA EULA before Install.
// Compiled against .NET Framework 4.7.2+ with System.IO.Compression.dll.
internal static class CudaSetup
{
    private sealed class Part
    {
        internal readonly string Name, Digest;
        internal readonly long Size;
        internal Part(string name, long size, string digest)
        { Name = name; Size = size; Digest = digest; }
    }
    private sealed class Bundle
    {
        internal readonly string Rel, Digest;
        internal readonly long Size;
        internal readonly Part[] Parts;
        internal Bundle(string rel, long size, string digest, params Part[] parts)
        { Rel = rel; Size = size; Digest = digest; Parts = parts; }
    }
    // Official redist manifests redistrib_13.0.2.json (runtime) and redistrib_13.0.1.json (BLAS).
    private const string BaseUrl = "https://developer.download.nvidia.com/compute/cuda/redist/";
    private static readonly Bundle[] Packages = {
        new Bundle("cuda_cudart/windows-x86_64/cuda_cudart-windows-x86_64-13.0.96-archive.zip",
            2873447, "a2ed875f9997aa24904fb70cc9db3acd9308433cde99bc8e63ec1271c9da31b4",
            new Part("cudart64_13.dll", 470640, "769440f43991b2af0fbc7ee69d77f6f6d60f7468f585ae7cf1fb86451a51fcb1")),
        new Bundle("libcublas/windows-x86_64/libcublas-windows-x86_64-13.0.2.14-archive.zip",
            401229263, "b03fd06fb14fa33e27fc441433fe74ccee9738b62c62a08d39960cb0ce9f1d14",
            new Part("cublas64_13.dll", 51776624, "b5846446f2a151ca24b74b8113d4ca32c52105ad89d4c2f1bc56a4ccffa9ea61"),
            new Part("cublasLt64_13.dll", 478140016, "680561bdc5d8a8c921e9ae974e6b60a6608c9d9fca8c0fd125e9da08c5c33ff1"))
    };

    private static void CheckDir(string path)
    {
        for (DirectoryInfo d = new DirectoryInfo(path); d != null; d = d.Parent)
        {
            var flags = File.GetAttributes(d.FullName);
            if ((flags & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != FileAttributes.Directory)
                throw new InvalidDataException("安装目录包含链接或重解析点，请改用本地普通目录。");
        }
    }
    private static bool PlainFile(string path)
    {
        FileAttributes flags;
        try { flags = File.GetAttributes(path); }
        catch (FileNotFoundException) { return false; }
        if ((flags & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
            throw new InvalidDataException("文件位置存在目录、链接或重解析点，已停止。");
        return true;
    }
    private static void Verify(Stream input, long size, string digest, string label, CancellationToken token)
    {
        if (input.Length != size) throw new InvalidDataException(label + " 大小不符，已停止，不覆盖现有文件。");
        using (var hash = SHA256.Create())
        {
            var buffer = new byte[256 * 1024];
            int n;
            while ((n = input.Read(buffer, 0, buffer.Length)) > 0)
            {
                token.ThrowIfCancellationRequested();
                hash.TransformBlock(buffer, 0, n, buffer, 0);
            }
            hash.TransformFinalBlock(buffer, 0, 0);
            if (!String.Equals(BitConverter.ToString(hash.Hash).Replace("-", ""), digest, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(label + " 的 SHA-256 不符，已停止，不覆盖现有文件。");
        }
    }
    private static bool Present(string folder, Part part, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        CheckDir(folder);
        string path = Path.Combine(folder, part.Name);
        if (!PlainFile(path)) return false;
        using (var file = File.OpenRead(path)) Verify(file, part.Size, part.Digest, part.Name, token);
        return true;
    }
    internal static bool Ready(string root)
    {
        try
        {
            string folder = Path.Combine(Path.GetFullPath(root), "engine");
            foreach (Bundle b in Packages)
                foreach (Part p in b.Parts)
                    if (!Present(folder, p, CancellationToken.None)) return false;
            return true;
        }
        catch (Exception) { return false; }
    }
    private static void Transfer(Stream from, Stream to, long size, CancellationToken token, Action<int> notify)
    {
        byte[] buf = new byte[256 * 1024];
        long count = 0;
        int previous = -1, n;
        while ((n = from.Read(buf, 0, buf.Length)) > 0)
        {
            token.ThrowIfCancellationRequested();
            count += n;
            if (count > size) throw new InvalidDataException("NVIDIA 组件超过预期大小，已停止。");
            to.Write(buf, 0, n);
            int percent = (int)(count * 100 / size);
            if (notify != null && percent != previous) notify(percent);
            previous = percent;
        }
        if (count != size) throw new InvalidDataException("NVIDIA 组件下载或解压不完整，请重试。");
    }
    private static void Fetch(Bundle b, Stream to, string name, Action<string> say, CancellationToken token)
    {
        // Some .NET Framework applications default to TLS 1.0. Keep OS defaults where available.
        if (ServicePointManager.SecurityProtocol != 0)
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        Uri uri = new Uri(BaseUrl + b.Rel);
        say("正在连接 NVIDIA，准备下载 " + name);
        for (int hop = 0; hop < 5; hop++)
        {
            token.ThrowIfCancellationRequested();
            if (uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort || uri.UserInfo.Length != 0 ||
                (uri.Host != "developer.download.nvidia.com" && uri.Host != "developer.download.nvidia.cn"))
                throw new InvalidDataException("NVIDIA 下载地址异常，已停止。");
            var request = (HttpWebRequest)WebRequest.Create(uri);
            request.AllowAutoRedirect = false;
            request.Timeout = 60000;
            request.ReadWriteTimeout = 60000;
            request.UserAgent = "Qwen4-2060 DependencySetup/1.0";
            using (token.Register(request.Abort))
            using (var response = (HttpWebResponse)request.GetResponse())
            {
                int status = (int)response.StatusCode;
                if (status == 301 || status == 302 || status == 303 || status == 307 || status == 308)
                {
                    uri = new Uri(uri, response.Headers["Location"]);
                    continue;
                }
                if (status != 200 || (response.ContentLength >= 0 && response.ContentLength != b.Size))
                    throw new InvalidDataException("NVIDIA 下载响应不符合预期，请稍后重试。");
                using (Stream stream = response.GetResponseStream())
                    Transfer(stream, to, b.Size, token, pct => say("下载 " + name + "  " + pct + "%"));
                return;
            }
        }
        throw new InvalidDataException("NVIDIA 下载跳转次数过多，已停止。");
    }
    private static void RemoveTemp(string folder, string path)
    {
        try { CheckDir(folder); if (PlainFile(path)) File.Delete(path); }
        catch (Exception) { /* Never follow links or remove directories during cleanup. */ }
    }
    private static void Unpack(string folder, Bundle b, ZipArchive zip, Part p, CancellationToken token)
    {
        if (Present(folder, p, token)) return;
        string member = Path.GetFileNameWithoutExtension(b.Rel) + "/bin/x64/" + p.Name;
        ZipArchiveEntry entry = zip.GetEntry(member);
        if (entry == null || entry.Length != p.Size) throw new InvalidDataException("NVIDIA 压缩包与预期不符，请重试。");
        string temp = Path.Combine(folder, ".cuda-" + Guid.NewGuid().ToString("N") + ".part");
        bool created = false;
        try
        {
            CheckDir(folder);
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                created = true;
                using (var source = entry.Open()) Transfer(source, output, p.Size, token, null);
                output.Position = 0;
                Verify(output, p.Size, p.Digest, p.Name, token);
            }
            token.ThrowIfCancellationRequested();
            CheckDir(folder);
            if (!PlainFile(temp)) throw new IOException();
            // Same-directory atomic move without overwriting an existing file.
            File.Move(temp, Path.Combine(folder, p.Name));
            created = false;
        }
        finally { if (created) RemoveTemp(folder, temp); }
    }
    private static string Run(string root, Action<string> say, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string folder = Path.Combine(Path.GetFullPath(root), "engine");
        CheckDir(folder);
        say("正在检查已有 NVIDIA 组件");
        bool[] needed = new bool[Packages.Length];
        for (int i = 0; i < Packages.Length; i++)
            foreach (Part part in Packages[i].Parts)
                if (!Present(folder, part, token)) needed[i] = true;
        for (int i = 0; i < Packages.Length; i++)
        {
            if (!needed[i]) continue;
            token.ThrowIfCancellationRequested();
            var b = Packages[i];
            string label = i == 0 ? "CUDA Runtime 13.0.96" : "cuBLAS 13.0.2.14";
            CheckDir(folder);
            string path = Path.Combine(folder, ".cuda-" + Guid.NewGuid().ToString("N") + ".zip");
            using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 262144, FileOptions.DeleteOnClose))
            {
                Fetch(b, file, label, say, token);
                say("校验 " + label);
                file.Position = 0;
                Verify(file, b.Size, b.Digest, label, token);
                file.Position = 0;
                using (var zip = new ZipArchive(file, ZipArchiveMode.Read, true))
                    foreach (Part part in b.Parts)
                    {
                        say("解压并校验 " + part.Name);
                        Unpack(folder, b, zip, part, token);
                    }
            }
        }
        token.ThrowIfCancellationRequested();
        return "";
    }
    internal static Task<string> Install(string root, Action<string> progress, CancellationToken token)
    {
        return Task.Run<string>(() => {
            try { return Run(root, progress ?? delegate(string ignored) {}, token); }
            catch (Exception e)
            {
                token.ThrowIfCancellationRequested();
                if (e is InvalidDataException) return e.Message;
                if (e is WebException) return "连接 NVIDIA 失败，请检查网络并重试。";
                if (e is UnauthorizedAccessException) return "没有写入权限，请将程序解压至可写的本地目录。";
                return "无法安装 NVIDIA 组件，请检查 engine 目录、文件占用和剩余空间后重试。";
            }
        }, token);
    }
}
