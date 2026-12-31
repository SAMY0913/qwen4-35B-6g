# Qwen4 本地模型下载与核验

程序使用 [AtomicChat 发布的 GGUF 量化版](https://huggingface.co/AtomicChat/Qwen4-35B-A3B-GGUF)。原始模型来自 [Qwen 官方仓库](https://huggingface.co/Qwen/Qwen4-35B-A3B)。两个仓库均标注 Apache-2.0。要使用本程序，请从下表选择一组，下载同组的两个分片并保留原文件名。仓库不含权重。

- **IQ2** 共 24,098,834,912 字节，约 22.44 GiB。两片放到程序根目录下的 `models/IQ2/`。
- **Q4** 共 35,869,561,312 字节，约 33.41 GiB。两片放到 `models/Q4/`。
- 两组同时安装需约 55.85 GiB，另留应用和运行空间。两组的第二片等长，但内容不同，不能混用或共用。

下载链接固定到 [发布仓库提交 `8e0c58c2d6f9e7d6702cf4b4e00803530802c250`](https://huggingface.co/AtomicChat/Qwen4-35B-A3B-GGUF/commit/8e0c58c2d6f9e7d6702cf4b4e00803530802c250)，也可查阅[该版本文件列表](https://huggingface.co/AtomicChat/Qwen4-35B-A3B-GGUF/tree/8e0c58c2d6f9e7d6702cf4b4e00803530802c250)。如发布站连接失败，可自行选择第三方镜像 hf-mirror.com。镜像由第三方运营，下载后仍须核对大小和 SHA-256。

| 分片 | 发布站下载 | 第三方备用 | 字节数 | SHA-256 |
| --- | --- | --- | ---: | --- |
| IQ2 1/2 | [Qwen4-35B-A3B-AD-IQ2_XS-PLE-00001-of-00002.gguf](https://huggingface.co/AtomicChat/Qwen4-35B-A3B-GGUF/resolve/8e0c58c2d6f9e7d6702cf4b4e00803530802c250/Qwen4-35B-A3B-AD-IQ2_XS-PLE-00001-of-00002.gguf) | [镜像](https://hf-mirror.com/AtomicChat/Qwen4-35B-A3B-GGUF/resolve/8e0c58c2d6f9e7d6702cf4b4e00803530802c250/Qwen4-35B-A3B-AD-IQ2_XS-PLE-00001-of-00002.gguf) | 12578576672 | `0067808d48a47a8db6550121f6ea49660fdcbb9fdae0a856ea177a2e713eb64d` |
| IQ2 2/2 | [Qwen4-35B-A3B-AD-IQ2_XS-PLE-00002-of-00002.gguf](https://huggingface.co/AtomicChat/Qwen4-35B-A3B-GGUF/resolve/8e0c58c2d6f9e7d6702cf4b4e00803530802c250/Qwen4-35B-A3B-AD-IQ2_XS-PLE-00002-of-00002.gguf) | [镜像](https://hf-mirror.com/AtomicChat/Qwen4-35B-A3B-GGUF/resolve/8e0c58c2d6f9e7d6702cf4b4e00803530802c250/Qwen4-35B-A3B-AD-IQ2_XS-PLE-00002-of-00002.gguf) | 11520258240 | `864fccf96080ea16aad8d15b85bab4fdae8a193b28ff44f6907bf6b3f1f1fae2` |
| Q4 1/2 | [Qwen4-35B-A3B-AD-Q4-Quality-00001-of-00002.gguf](https://huggingface.co/AtomicChat/Qwen4-35B-A3B-GGUF/resolve/8e0c58c2d6f9e7d6702cf4b4e00803530802c250/Qwen4-35B-A3B-AD-Q4-Quality-00001-of-00002.gguf) | [镜像](https://hf-mirror.com/AtomicChat/Qwen4-35B-A3B-GGUF/resolve/8e0c58c2d6f9e7d6702cf4b4e00803530802c250/Qwen4-35B-A3B-AD-Q4-Quality-00001-of-00002.gguf) | 24349303072 | `2ecf1c847fbb7a779c0afa53ae93c20a00fb4d5bc5089f2b97145c3060674c9a` |
| Q4 2/2 | [Qwen4-35B-A3B-AD-Q4-Quality-00002-of-00002.gguf](https://huggingface.co/AtomicChat/Qwen4-35B-A3B-GGUF/resolve/8e0c58c2d6f9e7d6702cf4b4e00803530802c250/Qwen4-35B-A3B-AD-Q4-Quality-00002-of-00002.gguf) | [镜像](https://hf-mirror.com/AtomicChat/Qwen4-35B-A3B-GGUF/resolve/8e0c58c2d6f9e7d6702cf4b4e00803530802c250/Qwen4-35B-A3B-AD-Q4-Quality-00002-of-00002.gguf) | 11520258240 | `87f93c3fa7af32de696c7d4442e76a193217ffc8ea75f7839930dc4180dc4a13` |

## 如何复核

在程序根目录打开 PowerShell，执行以下命令，逐一核对表中数值。若文件大小或哈希有误，请重新下载对应分片。

```powershell
Get-ChildItem -Path .\models\IQ2\*.gguf, .\models\Q4\*.gguf -File -ErrorAction SilentlyContinue |
    ForEach-Object {
        [pscustomobject]@{
            File = $_.Name
            Bytes = $_.Length
            SHA256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        }
    } | Format-List
```

## 核验依据与范围

- [发布方历史提交](https://huggingface.co/AtomicChat/Qwen4-35B-A3B-GGUF/commit/91ef407731fc5e4fef82bd6fe32f566ac220373d) 恢复了这四个文件的名称前缀。当前下载链接使用上文统一固定版本，避免后续分支变化。
- 核对了发布站文件列表与提交记录，并通过[第三方镜像的固定版本文件树](https://hf-mirror.com/api/models/AtomicChat/Qwen4-35B-A3B-GGUF/tree/8e0c58c2d6f9e7d6702cf4b4e00803530802c250?expand=true) 和[模型元数据](https://hf-mirror.com/api/models/AtomicChat/Qwen4-35B-A3B-GGUF?blobs=true) 交叉检查。四片的文件名、长度、LFS 对象 SHA-256 均与程序所用版本的本机完整哈希清单一致，文件实测长度也一致。这里使用 LFS 对象标识，不能用 Git blob ID 或 Xet 哈希代替。
- 未登录状态下请求镜像的四个固定下载地址，均返回 HTTP 206，响应范围为前 1024 字节，声明总长度与上表一致，样本与对应本机文件逐字节相同。本机直连发布站时 TLS 连接中断，未能验证该站直连传输。未从网络重新下载整套权重，抽样结果不能替代完整文件校验。
