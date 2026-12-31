# qwen4-35B 6g方案

**Qwen4-35B-A3B · RTX 2060 6 GB · Windows x64**

用一张 6 GB 显卡，在 Windows 桌面运行本地文字对话。权重分布在显存、内存和 SSD 上。6 GB 指显存容量，模型文件需要另外准备。

**[下载 Windows 便携版 ZIP · 161 MB](https://github.com/SAMY0913/qwen4-35B-6g/releases/download/v1.0.0/Qwen4-2060-v1.0.0-win-x64.zip)**　·　[发布页与校验值](https://github.com/SAMY0913/qwen4-35B-6g/releases/latest)　·　[技术路线与实测](docs/技术路线.md)　·　[模型下载与完整哈希](MODEL_DOWNLOADS.md)

![Qwen4 2060 浅色桌面首页](docs/home.png)

## 第一次打开

1. 在 Release 里下载 **Qwen4-2060-v1.0.0-win-x64.zip**，对照 SHA256SUMS.txt 核对文件，解压到可写的本地 SSD 目录。GitHub 的 Source code 压缩包只供开发。应用未经商业代码签名，请保留系统安全防护。
2. 双击解压目录下的 **Qwen4-2060.exe**，保留其余文件。首次会打开「模型管理」。建议先选 IQ2。阅读并同意适用的 NVIDIA 许可后，点「开始安装」。程序会下载 NVIDIA 运行库约 404 MB 和所选模型，校验 SHA-256。
3. 显示「已就绪」后提问。建议从 **IQ2 · 4K · 自动** 开始。模型可在右上角管理，切换后第一次提问会重新加载。文件齐备后可离线对话，无需 Python、Blender、外部浏览器或完整 CUDA Toolkit。

|选项|模型文件|建议可用空间|上下文设置|
|---|---:|---:|---|
|IQ2 · 速度优先|24.10 GB|30 GB|4K、8K、32K、64K、128K、256K|
|Q4 · 较高量化精度|35.87 GB|42 GB|4K、8K|
|两种都装|59.97 GB|66 GB|每次加载一种|

**下载较慢时**，模型可暂停后继续。默认从 Hugging Face 获取，也可手动选择第三方镜像或从本地文件夹复制同一版本的两片 GGUF。复制时要给原文件留足额外空间。两种模型的第二片长度相同，内容不同，不能混用。

[Qwen 官方原始模型](https://huggingface.co/Qwen/Qwen4-35B-A3B) 供查阅模型说明与获取原始权重。本程序读取 [AtomicChat GGUF 量化版](https://huggingface.co/AtomicChat/Qwen4-35B-A3B-GGUF/tree/8e0c58c2d6f9e7d6702cf4b4e00803530802c250)。两者格式不同。软件包和源码均不附带模型。

<details><summary>查看首次安装界面</summary>

![空目录首次安装](docs/setup.png)

</details>

## 适配条件

- 实测 Windows 10 x64、NVIDIA RTX 2060 6 GB、Ryzen 5 2600X、16 GB 内存及 SSD。建议 AVX2 处理器、16 GB 或更多内存、支持 CUDA 13 的 NVIDIA 驱动。SM75 变体针对这张卡构建。其他显卡、系统和驱动组合未充分验证。
- 启动前至少留出 3500 MiB 可用显存，建议超过 4032 MiB。显存紧张时先退出占用显存较大的应用。系统文件缓存、主存和 SSD 会影响长尾延迟。256K 是可选配置上限，未实测填满。
- 缺少系统组件时，从微软安装 [.NET Framework 4.8](https://dotnet.microsoft.com/download/dotnet-framework/net48)、[Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) 和 [VC++ x64 运行库](https://aka.ms/vs/17/release/vc_redist.x64)。
- 使用或再分发前请阅读并同意[适用的第三方条款](THIRD_PARTY_NOTICES.md)。这是独立桌面项目，与模型、硬件和引擎厂商无官方隶属关系。

## 日常操作

- 拖动首页的 3D 显卡转动，双击复位。浅色为默认主题，右上角可切换深色。
- 输入区只有一个思考强度菜单。自动按题目需要分配，低直接回答，中适合一般计算和代码，高适合多步问题，深度提供更长的思考预算。耗时取决于任务，深度仍可能出错。可停止生成，按需开启计算器和答案校验。
- 支持粘贴、读取 UTF-8 文本和多轮对话。历史超出上下文时会提示。进入「文件与备份」选择回答输出目录，手动保存或自动保存完整回答。会话和备份为本地明文，请妥善保存。升级前请先导出备份。
- 本机文本 API 使用 127.0.0.1:18087，无认证，请勿暴露到公网。支持流式输出和停止请求。程序没有通用 Shell、远程控制或任意工具执行权限。

[接口、性能数据与构建方法](docs/技术路线.md) · [3D 显卡建模与格式](维护/显卡/README.md) · [引擎补丁说明](维护/引擎/说明.md)
