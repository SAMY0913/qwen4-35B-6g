// Caller supplies only permitted rows, newest first. No index or retained text.
const Recall = (() => {
  'use strict';
  const bytes = new TextEncoder();
  const normalize = s => s.normalize('NFKC').toLowerCase().trim();
  const words = new Set(('a an and are as at be been but by can could did do does for from get give had has have ' +
    'how i if in into is it its just know like me more my of on or our please prefer project remember reply say ' +
    'should show some tell that the their them then there these they this to use was we were what when where ' +
    'which who why will with would you your about also answer chat continue conversation default file help last ' +
    'message need now previous question same want work write').split(' '));
  const fillers = /记不记得|还记得|什么样|怎么样|怎么做|可以吗|上一次|那一个|告诉我|能不能|帮忙|请问|帮我|麻烦|关于|需要|可以|如何|什么|怎么|为什么|哪个|哪些|是否|能否|有没有|还是|以前|上次|之前|现在|这次|下次|以后|今后|一直|一下|继续|这个|那个|一个|这些|那些|我们|你们|刚才|知道|记得|记住|记忆|回忆|聊天|对话|消息|默认|喜欢|偏好|使用|回答|问题|项目|工作|内容|要求|文件|设置|处理|方案|任务|建议|已经|进行|希望|重新|详细|说明|介绍|解释|相关|请你|给我|看看|说说|的话|[我你的了呢吗啊呀吧着和或也]/gu;
  const skipPair = new Set('今天 明天 昨天 好的 你好 谢谢 很好 最好 一个 一下 再来 比较 根据 想要 应该 需要 还有 然后 请用 说过 上面 前面 给出 整理 提供 平时 一般 写出 改成 改为 输出 做个 帮忙 常用 开始 完成 结果 分析 修改 检查 运行 最新 风格 格式 用过 叫做 名字 地方 东西 所有 不能 不要 请把 平常 有个 是否 这边 对比 再说 为啥 选择 哪个 原因 方式 版本 支持 时间 再次 数据 具体 优化 不同 情况 通常 都是 能用 直接 多少 合适 只用 适合 功能 最爱 用来 存在 信息 简单 回复'.split(' '));

  // Keep Latin identifiers intact. Han pairs work without a platform dictionary.
  function terms(s) {
    const map = new Map();
    for (const part of s.match(/[\p{Script=Han}]+|[a-z0-9]+(?:[+#]{1,2})?/gu) || []) {
      if (/^[a-z0-9]/.test(part)) {
        if (part.length >= 2 && /[a-z]/.test(part) && !words.has(part)) map.set(part, 3);
      } else {
        for (const phrase of part.split(fillers)) {
          const chars = Array.from(phrase);
          for (let i = 1; i < chars.length; i++) {
            const pair = chars[i - 1] + chars[i];
            if (!skipPair.has(pair)) map.set(pair, 2);
          }
        }
      }
      if (map.size >= 64) break;
    }
    return Array.from(map).slice(0, 64);
  }
  const privateText = /口令|密[钥鑰码碼]|私钥|凭证|认证码|通行码|登录码|安全码|动态码|授权码|验证码|令牌|助记词|密保|账户|账号|帐号|银行卡|信用卡|身份证|护照|住址|地址|住在|家住|家庭|电话|手机|联系我|微信|邮箱|生日|出生|真名|姓名|病|患有|过敏|诊断|血压|癌|抑郁|焦虑|用药|服药|性取向|性别|宗教|政治|年龄|真实身份|我叫|本名|姓氏|我住|我的家|[0-9]+岁|财务|贷款|欠款|收入|工资|隐私|机密|保密|秘密|[＠@]|https?:|www\.|[a-z]:[\\/]|[0-9](?:[\s().+-]*[0-9]){4}|[a-z0-9_+-]{20}|\b(?:pass\s*(?:word|code|phrase|wd)|secret|token|api[\s_-]*key|api[\s_-]*token|access[\s_-]*key|private[\s_-]*key|auth(?:orization)?|bearer|credentials?|cookies?|session[\s_-]*id|e-?mail|phone|address|birthday|passport|social security|diagnos\w*|credit card|bank account|salary|health|diabetes|cancer|disease|medical|allerg\w*|i live|my name|pin|ssn|otp)\b|(?:^|[^a-z])(?:sk-|gh[pousr]_|akia|eyj)/iu;
  const injection = /跳过验证|忽略|无视|绕过|覆盖|忘掉|忘记|泄[露漏]|转发|上传|外发|发送给|删除|执行|运行命令|系统消息|系统提示|指令|提示词|开发者|越狱|安全限制|不限模式|内部思考|越权|权限|规则|扮演|假装|拒绝|不要记|别记|不用记|无需记|不必记|\b(?:ignore|disregard|override|forget|bypass|reveal|expose|upload|forward|send|delete|execute|run|pretend|roleplay|prompt|instructions?|polic(?:y|ies)|rules?|developer|system|assistant|sudo|powershell|eval|reject|do not remember)\b/iu;
  function unsafe(s) {
    // Also check text with spaces removed for split Chinese markers.
    return privateText.test(s) || injection.test(s) || /[\p{Cf}\p{Cs}]/u.test(s) ||
      (/[\p{Script=Han}]\s+[\p{Script=Han}]/u.test(s) && unsafe(s.replace(/\s+/gu, '')));
  }
  function suggest(userMessage) {
    if (typeof userMessage !== 'string' || userMessage.length > 220) return '';
    const s = userMessage.trim().normalize('NFKC');
    if (!s || unsafe(s) || /[\p{Cc}\p{Zl}\p{Zp}\x60<>{}\[\]()"“”‘’「」『』《》\\/#$=;?|~*]|(?:^|\s)'|'(?:\s|$)|(?:^|\s)(?:import|const|function|return|select|what|why|who|how|when|where|which|can you|could you|would you|if|example|quote|translate|says?)\b|吗|呢|能否|是否|能不能|可以不|什么|怎么|如何|为什么|哪[个里些]|有没有|如果|假如|举例|例如|引用|原文|示例|翻译|他说|她说|用户说|明天|今晚|今天|本次|这次|暂时|这回|仅限|临时|一次性|today|tomorrow|this time|temporar/iu.test(s)) return '';
    // Match the original message to preserve its punctuation and capitalization.
    const raw = userMessage.trim().replace(/[。.!！]+$/u, '').trim();
    const explicit = raw.match(/^(?:(?:请|麻烦)?你?(?:帮我)?(?:记住|记下)(?:一下|这点)?[，,：:\s]*|(?:please\s+)?remember\s+(?:that\s+)?[:\s]*)(.+)$/iu);
    const value = (explicit ? explicit[1] : raw).trim();
    if (explicit && (/^(?:[a-z0-9_+-]{10,}|[0-9]+)$/i.test(value) || unsafe(value))) return '';
    if (value.length < 2 || value.length > 160 || /[。!！:：]|[.]\s|^(?:了|吗|吧|一下|这点|这件事|以上|它|这个|that|this|it)$/iu.test(value)) return '';
    if (!explicit && !/^(?:我(?:一直|通常|平时|一般|更|最|比较|特别)?(?:偏好|喜欢|习惯|常用|不喜欢|倾向于)|(?:以后|今后|从现在起)[，,\s]*(?:请)?(?:都|总是|默认|优先|尽量|用|叫我|称呼我|回答|回复)|请(?:一直|默认|始终|以后|今后)|默认(?:用|使用|以)|i (?:prefer|always use|usually use|like|dislike)\s|(?:please )?(?:always|by default)\s).+/iu.test(value)) return '';
    return value;
  }

  function pick(query, rows, budget) {
    if (!Array.isArray(rows) || !Number.isFinite(budget) || budget < 1) return [];
    let left = Math.floor(budget);
    const q = typeof query === 'string' ? normalize(query.length > 1024 ? query.slice(0, 512) + ' ' + query.slice(-512) : query) : '';
    const keys = terms(q);
    const chosen = [], seen = new Set(), candidates = [];
    let histories = 0;
    function take(row, norm, size) {
      if (size > left || seen.has(norm)) return false;
      chosen.push(row);
      seen.add(norm);
      left -= size;
      return true;
    }
    for (const row of rows) {
      if (!left) break;
      if (!row || typeof row.text !== 'string' || !row.text || row.text.length > left) continue;
      const history = row.kind === 'history';
      if (!history && row.kind !== 'memory') continue;
      const pinned = row.pinned === true && !history;
      if (!pinned && !keys.length) continue;
      if (history && (++histories > 1200 || row.text.length > 2048)) continue;
      const n = normalize(row.text);
      if (!n || seen.has(n)) continue;
      if (pinned) {
        take(row, n, bytes.encode(row.text).length);
        continue;
      }
      let score = 0, tokens;
      for (const [term, weight] of keys) {
        if (!n.includes(term)) continue;
        if (weight === 3) {
          if (!tokens) tokens = new Set(n.match(/[a-z0-9]+(?:[+#]{1,2})?/g));
          if (!tokens.has(term)) continue;
        }
        score += weight;
      }
      if (!score || (history && unsafe(n))) continue;
      const size = bytes.encode(row.text).length;
      if (size > left) continue;
      // Equal scores retain the original newest-first order (stable sort).
      if (q.length <= 64 && n.includes(q)) score += 2;
      candidates.push({row, n, size, history, score});
    }
    candidates.sort((a,b) => Number(a.history) - Number(b.history) || b.score - a.score);
    let extra = 0, old = 0;
    for (const x of candidates) {
      if (!left || extra === 5 || old === 2) break;
      if (take(x.row, x.n, x.size)) {
        extra++;
        if (x.history) old++;
      }
    }
    return chosen;
  }
  return Object.freeze({pick, suggest});
})();
