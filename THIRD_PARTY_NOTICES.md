# 第三方软件、标志和许可

本项目是一款独立的 Windows 桌面客户端。Qwen、NVIDIA、Microsoft 等名称和标志归各自权利人所有，仅用于说明兼容对象及识别相关组件。项目未获这些厂商官方背书。图标文件的许可不授予商标权。项目自有代码的许可不改变下列第三方条款。

## 应用和源码

| 组件 | 来源和适用条款 |
| --- | --- |
| PolyStrata v0.2.20-poly.18 | [上游固定提交](https://github.com/simplexai-labs/PolyStrata/tree/1d358f5cc985e559ff9ec0517c23836cb659e4a5) 与 [MIT 许可](licenses/polystrata/LICENSE.txt)。标准引擎与本地调整的 SM75 变体共用该上游版本，后者包含 CPU 专家分块等改动。 |
| 引擎所用及上游附带的第三方代码 | [原始许可目录](licenses/polystrata/third-party/) 保留 ggml、llama.cpp、gguf-py、stb、sfnx、xgrammar、DLPack、Zstandard 及其他依赖的声明。部分组件仅用于构建或上游其他功能。 |
| Microsoft.Web.WebView2 SDK 1.0.3537.50 | [微软 NuGet 包](https://www.nuget.org/packages/Microsoft.Web.WebView2/1.0.3537.50) 中的 Core、WinForms 和 x64 Loader。保留 [LICENSE](licenses/webview2/LICENSE.txt) 及 [NOTICE](licenses/webview2/NOTICE.txt)。 |
| Qwen 图标 | 图形来源为 [Lobe Icons](https://github.com/lobehub/lobe-icons)，[MIT 许可](licenses/lobehub/LICENSE.txt)。 |
| CPython 3.13.10 Windows x64 | 桌面核心使用未修改的解释器和选取的标准库。详见 [Windows 发行许可及附加条件](licenses/python/LICENSE-Windows.txt)、[CPython 内含组件署名](licenses/python/CPython-3.13.10-license.rst)、[Expat](licenses/python/Expat-COPYING.txt)、[OpenSSL 3.0.18](licenses/python/OpenSSL-LICENSE.txt) 及 [liblzma](licenses/python/XZ-COPYING.txt)。 |
| regex 2026.12.32 | [PyPI](https://pypi.org/project/regex/2026.12.32/) 的 CPython 3.13 x64 构建。[许可及署名](licenses/regex/LICENSE.txt) 涵盖原有 Python 代码及 Apache 2.0 许可的新增部分。 |
| PyInstaller 6.22.3 | 使用原版引导程序打包。参见 [引导程序例外、运行时挂钩及相关许可](licenses/pyinstaller/COPYING.txt) 和 [上游说明](https://pyinstaller.org/en/stable/license.html)。 |

使用或再分发本 Windows 版时，须遵守 [CPython Windows 版附加条件](licenses/python/LICENSE-Windows.txt) 中适用于 Microsoft Distributable Code 的条款。须保留微软的版权、商标和专利通知，限适用的微软系统、运行环境或应用平台使用，不得冒用微软商标或暗示微软背书，不得将这些组件用于恶意、欺骗性或非法程序。再分发时须要求后续分发者和最终用户同意同等保护条款。

## 需要另外取得的组件

- **NVIDIA CUDA**。公开压缩包不含下表中的三个 DLL。选择下载安装前，请阅读并接受 NVIDIA 官方条款。下载的组件受各自的 [CUDA 13.0.1 许可](https://docs.nvidia.com/cuda/archive/13.0.1/eula/index.html) 和 [CUDA 13.0.2 许可](https://docs.nvidia.com/cuda/archive/13.0.2/eula/index.html) 约束。两个下载包附带相同的 [原始协议及第三方声明](licenses/nvidia/CUDA-13.0-LICENSE.txt)。CUDA 组件供本程序在 NVIDIA GPU 上使用，须保留原有声明。不得将 SDK 作为独立产品再分发，也不得让本项目的开源许可覆盖 NVIDIA 专有组件。
- **Windows 运行环境**。若系统缺少相应组件，请从微软获取 [Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) 和 [Visual C++ x64 Redistributable](https://learn.microsoft.com/cpp/windows/latest-supported-vc-redist)。这些组件受微软各自的条款约束。
- **模型权重**。公开包不含 GGUF 模型。使用者应从可信来源取得模型，并遵守相应模型及量化版本的条款。

| 组件 | NVIDIA 版本清单 | 所需文件 |
| --- | --- | --- |
| CUDA Runtime 13.0.96 | [13.0.2 清单](https://developer.download.nvidia.com/compute/cuda/redist/redistrib_13.0.2.json) | cudart64_13.dll |
| cuBLAS 13.0.2.14 | [13.0.1 清单](https://developer.download.nvidia.com/compute/cuda/redist/redistrib_13.0.1.json) | cublas64_13.dll、cublasLt64_13.dll |
