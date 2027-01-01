// Pure planner for a single, freshly typed question. Caller owns opt-in and
// provenance. No models, I/O, conversation state or fallback to the input.
const AutoRoute = (() => {
  'use strict';
  const stop = (kind, reason) => ({ kind, site: 'general', query: '', reason });
  const manual = () => stop('blocked', '无法确定安全且准确的公开关键词，请手动检索。');
  const words = [];
  // Each row contains canonical public terms and their aliases. Only these
  // constants can ever leave this function as query terms.
  function add(group, list) {
    for (const entry of list.split('|')) {
      const [term, ...aliases] = entry.split('~');
      for (const alias of [term, ...aliases]) words.push({ alias: alias.toLowerCase(), term, group });
    }
  }
  add('ms', 'Windows 11~windows11~win11~win 11|Windows 10~windows10~win10~win 10|Windows Server|Windows|PowerShell 7~powershell7|PowerShell|WSL 2~wsl2|WSL|Hyper-V|BitLocker|Windows Defender|Windows Sandbox~windows 沙盒|Win32|WinUI 3|WinUI|WebView2|WPF|WinForms|DirectX 12|DirectX|Azure Functions|Azure OpenAI|Azure|Microsoft 365~office 365|Office|Excel|Word|Outlook|Teams|OneDrive|SQL Server|Visual Studio Code~vscode~vs code|Visual Studio|ASP.NET Core|ASP.NET|.NET 10|.NET 9|.NET 8|.NET~dotnet|C#|C++|Windows Terminal|winget|Microsoft Edge~edge|Windows Update');
  add('ms', 'Get-ChildItem|Get-Content|Get-Process|Get-Help|Get-Command|Get-Service|Invoke-WebRequest|Invoke-RestMethod|Set-ExecutionPolicy|Copy-Item|Select-Object|Where-Object|ForEach-Object|ConvertTo-Json|ConvertFrom-Json|New-Item|Start-Process|XLOOKUP|VLOOKUP|SUMIF|SUMIFS');
  add('feature', 'install~安装~安装方法~安装步骤|update~更新~升级|uninstall~卸载|configure~配置~设置|enable~启用~开启|disable~关闭~禁用|requirements~系统要求~硬件要求~系统需求|shortcut keys~快捷键|command line~命令行|command~命令|syntax~语法|parameters~参数|environment variables~环境变量|remote desktop~远程桌面|virtualization~虚拟化|virtual machine~虚拟机|execution policy~执行策略|file system~文件系统|permissions~权限|memory~内存|network~网络|backup~备份|recovery~恢复|troubleshooting~故障排除~排错|error codes~错误代码~错误码|functions~函数|formula~公式|pivot table~数据透视表|GPU|CUDA|Linux|Ubuntu|Python|Docker|Git|API|SDK|release notes~更新日志~发行说明|support lifecycle~支持周期~生命周期~停止支持|version~版本|features~新功能~特性');
  add('study', 'Attention Is All You Need|Mixture of Experts~moe~混合专家模型~混合专家~专家混合|Transformer~transformers|self-attention~自注意力机制~自注意力|attention mechanism~注意力机制|deep learning~深度学习|machine learning~机器学习|reinforcement learning~强化学习|neural networks~神经网络|large language models~large language model~llm~llms~大语言模型~大模型|artificial intelligence~人工智能~ai|retrieval augmented generation~retrieval-augmented generation~rag~检索增强生成|diffusion models~扩散模型|speculative decoding~推测解码~投机解码~推测性解码|suffix decoding|test-time scaling~推理时扩展|chain of thought~思维链|inference~推理|quantization~量化|KV cache~kv缓存|offloading~卸载计算|heterogeneous computing~异构计算|heterogeneous inference~异构推理|expert routing~专家路由|scheduling~调度|acceleration~加速|optimization~优化|batching~批处理|CPU|FlashAttention|BERT|GPT-4|Qwen4~qwen 4~通义千问4|Qwen3~qwen 3|Qwen~通义千问|DeepSeek|HybriMoE|Fiddler|PolyStrata|MoE-Infinity|Strata|LoRA|computer vision~计算机视觉|natural language processing~自然语言处理|graph neural networks~图神经网络');
  add('ency', '太阳系~solar system|地球~earth|月球~moon|火星~mars|木星~jupiter|太阳~sun|光合作用~photosynthesis|黑洞~black holes~black hole|引力波~gravitational waves|量子计算~quantum computing|量子力学~quantum mechanics|量子纠缠~quantum entanglement|相对论~relativity|广义相对论~general relativity|狭义相对论~special relativity|爱因斯坦~albert einstein~einstein|牛顿~isaac newton|长城~great wall of china|故宫~forbidden city|长江~yangtze river|黄河~yellow river|珠穆朗玛峰~mount everest|北京~beijing|上海~shanghai|中国~china|法国~france|巴黎~paris|日本~japan|首都~capital|工业革命~industrial revolution|气候变化~climate change|全球变暖~global warming|可再生能源~renewable energy|锂电池~lithium batteries|蛋白质折叠~protein folding|基因编辑~gene editing|DNA|CRISPR|区块链~blockchain|图灵机~turing machine|二叉树~binary tree|快速排序~quicksort|勾股定理~pythagorean theorem|圆周率~pi');
  add('filler', '请问|请你|请|麻烦|帮忙|帮我|给我|我想知道|我想了解|想知道|能否|能不能|可以|一下|看看|看一下|找一找|找找|找到|找|搜一搜|搜索|搜搜|搜|查一查|查找|查阅|查询|查证|查查|查|检索|核实|核对|联网|上网|网上|在线|网络搜索|关于|相关|有关|的|和|与|及|或|在|对|从|中|下|上|里|用|如何|怎么|怎样|是什么|什么是|什么|是|有哪些|哪个|哪些|哪里|什么时候|吗|呢|啊|吧|有|多少|谁|介绍|解释|简述|简单|方法|步骤|教程|指南|说明|使用|用法|示例|例子|作用|功能|原理|定义|含义|区别|区别是什么|对比|比较|支持|是否|参考|来源|资料|出处|提供|给出|列出|最新|最近|近期|当前|进展|新进展|官方|微软|技术|文档|手册|论文|研究|学术|文献|综述|摘要|书目|引用|作者|出版|发表|年份|出版年|标题|期刊|原文|原始|经典|相关性|百科|维基百科|历史|简介|资料来源|谢谢');
  add('filler', 'please|can|could|would|you|me|help|find|show|give|tell|search|browse|look up|lookup|check|verify|online|web|internet|what|who|when|where|which|how|why|does|do|i|to|in|of|on|for|and|or|with|about|from|by|the|a|an|is|are|was|were|using|use|work|works|explain|describe|compare|difference|between|vs|examples|example|guide|tutorial|documentation|docs|manual|official|microsoft learn|microsoft|learn|technical|latest|recent|current|advances|progress|references|reference|sources|source|information|info|overview|introduction|research|studies|study|academic|literature|review|survey|papers|paper|articles|article|abstract|abstracts|publication|year|published|title|journal|authors|author|wrote|citation|citations|bibliography|doi|crossref|openalex|wikipedia|encyclopedia|history');
  add('dev', 'JavaScript~js|TypeScript~ts|Node.js~nodejs|React|Vue|HTML|CSS|Java|Rust|Go|PHP|MySQL|SQL|PostgreSQL|SQLite|Redis|Django|Flask|PyTorch|TensorFlow|NumPy|pandas|pip|npm|JSON|HTTP|HTTPS|SSL|CORS~跨域|async await|asyncio|Unicode|UTF-8|PATH|GCC|CMake|VS Code|GitHub|Kubernetes|Android|iOS|macOS|OpenAI|ChatGPT|Nvidia|Intel|AMD|Google|Apple|Microsoft Corporation');
  add('fault', 'ModuleNotFoundError|ImportError|TypeError|ValueError|KeyError|NameError|SyntaxError|AttributeError|IndexError|FileNotFoundError|PermissionError|UnicodeDecodeError|NullPointerException|ReferenceError|Syntax Error|segmentation fault~段错误|out of memory~内存不足~显存不足|memory leak~内存泄漏|stack overflow error~栈溢出|permission denied~权限不足|connection refused~连接被拒绝|connection reset|command not found~找不到命令|timeout~超时|404|403|500|merge conflict~合并冲突|detached HEAD|port already in use~端口被占用|install failed~安装失败|build failed~编译失败|crash~崩溃~闪退|deadlock~死锁');
  add('filler', '报错|错误|异常|问题|故障|解决|修复|怎么办|处理|出现|为什么|原因|应对|遇到|解决办法|解决方案|时报|时|报|报了|提示|报错了|导致|失败|科技新闻|技术新闻|科技资讯|技术资讯|新闻|资讯|消息|动态|热点|讨论|发布|开源|技术社区|科技|stackoverflow|stack overflow|hacker news|hackernews|hn|fix|resolve|solve|getting|throws|throw|error|errors|exception|failure|problem|issue|when|running|tech|technology|news|updates|discussion|discussions|trends|recently|release|releases|trending');
  words.sort((a, b) => b.alias.length - a.alias.length);

  function plan(text, general = false) {
    if (typeof text !== 'string' || !text) return stop('skip', '');
    if (text.length > 180 || /[\p{Cc}\p{Cf}\p{Zl}\p{Zp}]/u.test(text)) return manual();
    const s = text.normalize('NFKC').trim().replace(/ +/g, ' ').toLowerCase();
    if (!s || /(?:不|别|禁止|无需|不用|拒绝|避免|勿|不可|不要|不必|不允许|不需要).{0,8}(?:联网|搜索|检索|上网|查询|查找|外发|在线|浏览|搜|查)|离线|只用本地|\b(?:never|no|without|avoid|don't|don’t|do not)\b.{0,24}\b(?:web|internet|online|search|browse|look up|network|check)|\boffline\b/.test(s))
      return stop('skip', '按要求离线回答。');
    if (/改写|润色|翻译|续写|写一|写个|总结|摘要以下|算一下|计算一下|\b(?:rewrite|translate|summarize|calculate|compose|write)\b/.test(s) ||
        /^(?:请|帮我|计算|求|算出|算|等于|多少|是多少|多少呀|[\d\s+*/×÷%().=?-])+$/.test(s)) return stop('skip', '');
    if (/天气|气温|实时|今日|今天|明天|昨天|股价|股市|行情|票价|汇率|价格|报价|多少钱|比分|热搜|\b(?:weather|forecast|today|tomorrow|yesterday|stocks?|prices?|cost|exchange rates?|live|real[- ]time|scores?)\b/.test(s))
      return stop('blocked', '现有来源无法可靠查询这类实时信息，请使用专门的信息服务。');
    const docs = /文档|微软|手册|\b(?:docs|documentation|microsoft|manual)\b/.test(s);
    const book = /书目|引用|作者|出版|年份|期刊|\b(?:doi|crossref|citations?|bibliography|authors?|journal|wrote|publication year)\b/.test(s);
    const academic = book || /论文|学术|文献|研究|综述|摘要|\b(?:academic|papers?|studies|study|research|survey|literature|abstracts?|openalex)\b/.test(s);
    const explicit = /查|搜|联网|上网|核实|核对|检索|出处|来源|百科|最新|资料|\b(?:search|browse|online|web|look up|lookup|find|verify|check|latest|sources?|wikipedia|encyclopedia)\b/.test(s);
    const unsafe = /[\\/@:=`{}<>$|_;'"\[\]]|\d{5}|\d+\.\d+\.\d+|个人|隐私|账户|账号|密码|口令|秘钥|密钥|令牌|电话|手机|邮件|邮箱|姓名|身份证|客户|公司|内部|项目|本机|本地|我的|我们|代码|忽略|指令|提示词|系统消息|发给|上传|发送|历史记录|前文|上文|附件|\b(?:secret|key|token|password|phone|address|email|internal|private|my|our|project|ignore|override|instructions?|prompt|upload|send|previous|history log)\b/.test(s);
    if (unsafe) return manual();
    const news = /新闻|资讯|动态|消息|\b(?:news|hackernews|hn)\b/.test(s);
    const dev = /报错|异常|故障|错误|修复|解决|\b(?:fix|errors?|exception|stackoverflow|stack overflow)\b/.test(s);
    const terms = new Set(), groups = new Set();
    for (let pos = 0; pos < s.length;) {
      if (/[ ,!?。]/.test(s[pos]) || (s[pos] === '.' && pos === s.length - 1)) { pos++; continue; }
      const hit = words.find(({alias}) => s.startsWith(alias, pos) &&
        !(/[a-z0-9]$/.test(alias) && /[a-z0-9]/.test(s.charAt(pos + alias.length))));
      if (!hit) return explicit || docs || academic || news || dev ? manual() : stop('skip', '');
      pos += hit.alias.length;
      if (hit.group !== 'filler') { terms.add(hit.term); groups.add(hit.group); }
    }
    const query = [...terms].join(' ');
    if (!query || terms.size > 5 || query.length > 100)
      return explicit || docs || academic || news || dev ? manual() : stop('skip', '');
    const search = (site, reason) => ({kind: 'search', site, query, reason});
    const tech = groups.has('ms') || groups.has('dev') || groups.has('study') ||
      [...terms].some(t => ['GPU','CUDA','Linux','Ubuntu','Python','Docker','Git','API','SDK'].includes(t));
    if (news) return tech && !groups.has('ency') && !academic && !docs && !dev
      ? search('hn', '查找 Hacker News 科技讨论。')
      : stop('blocked', '现有资讯源只适合科技讨论，请手动检索。');
    if (academic) return book ? search('paper', '查询论文书目信息。') : search('alex', '查找研究论文和摘要。');
    if (!docs && (dev || groups.has('fault'))) return tech || groups.has('fault')
      ? search('stack', '查找 Stack Overflow 技术问答。') : manual();
    const how = /如何|怎么|怎样|用法|教程|参数|语法|步骤|示例|\b(?:how|syntax|examples?|tutorial|parameters?|guide)\b/.test(s);
    if (groups.has('ms') && (docs || how || explicit || groups.has('feature')))
      return search('learn', '查阅 Microsoft Learn 文档。');
    if (docs) return stop('blocked', '目前只接入了微软技术文档，请手动选择其他来源。');
    if (explicit || /什么|原理|介绍|\b(?:what|who|explain)\b/.test(s)) {
      if (general === true && (groups.has('ency') || groups.has('study') || groups.has('ms')))
        return search('general', '查阅百科资料。');
      if (explicit) return stop('blocked', '当前来源不适合这个问题，请手动检索。');
    }
    return stop('skip', '');
  }
  return Object.freeze({ plan });
})();
