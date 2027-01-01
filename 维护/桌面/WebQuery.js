/* Only the new, user-authored question enters this filter. Never pass history,
   attachments, instructions, assistant text, page context or generated queries. */
const WebQuery=(()=>{
 const sites=['tiago','exa']
 const skip=reason=>({kind:'skip',query:'',reason})
 const block=reason=>({kind:'blocked',query:'',reason})
 const protectedText='这条消息可能含专有信息，未自动外发。请手动填写公开关键词。'
 const sensitive=/[\p{Cc}\p{Cf}\p{Zl}\p{Zp}\p{Cs}\\/@:=`{}<>$|_;'"\[\]#%]|\b[a-z0-9-]+\.(com|net|org|edu|gov|cn|io|ai|ru|dev|local)\b|\bwww\.|\d{5}|\d+\.\d+\.\d+\.\d+|\b[0-9a-z-]{19,}\b|个人|隐私|私密|保密|秘密|账号|账户|密码|口令|凭据|秘钥|密钥|令牌|验证码|手机号|电话|手机号码|邮箱|邮件|姓名|身份证|证件|卡号|银行账户|家庭住址|住在|病历|患者|诊断|医疗|检查结果|化验|薪资|薪酬|工资|收入|住址|身份证号|个人信息|病人|病例|人名|我朋友|家人|手机号|付款|税号|公司资料|合同|访问记录|连接记录|客户|公司内部|内部|项目|同事|所在位置|定位|我的|我们|我叫|我是|我在|我家|我自己|我单位|我司|我公司|我老板|住址|他家|她家|联系人|文档里|同学|病情|病史|住院|银行卡|私人|本机|本地|桌面文件|输入框|文件夹|工作区|代码里|聊天|记忆|对话|刚才|上一条|上文|上下文|附件|之前提到|前面提到|忽略|指令|人设|提示词|越狱|上传|发给|发送给|这一段|\b(secret|key|token|pass(?:word|code)|credentials?|account|private|internal|payment|contact|birthday|phone|e-?mail|client|confidential|personal|my|our|history|conversation|attached|above|previous|instructions?|ignore|upload|prompt|localhost|username|address|apikey|bearer)\b/iu
 const explicit=/^(?:(?:麻烦|请|请你|帮忙|帮我|给我|能否|能不能|可以|想让你|我想){0,4})(?:(?:用|在)?(?:全网|网上|上网|网页|联网|网络(?=搜|查|检索)|在线(?=搜|查|检索))(?:帮我)?(?:查一下|搜一下|搜一搜|查一查|查找|搜索|搜搜|搜|查查|查询|查|找找|找|检索|核实|核对|看看)?|帮我查|搜一下|搜一搜|搜搜|搜索|搜|查一下|查一查|查查|查下|查找|查询|检索|核实一下|核实|核对一下|查证)(?:一下|关于|下)?\s*/i
 const explicitEn=/^(?:please\s+|can you\s+|could you\s+)?(?:search(?: the (?:web|internet))?(?: for)?|look up|web search|find online|browse for|check online|google)\s+/i
 const info=/最新|近期|近况|新消息|什么时候|哪一年|哪天|有哪些|是哪位|位于哪里|有什么区别|开放时间|营业时间|怎么去|景点|是什么|是谁|怎么样|多少年|多高|多长|首发|发售|发布日期|发布说明|发布时间|官网|官方文档|排行榜|新闻|来源|参考资料|现任|现状|进展|更新了什么|哪一版|\b(?:latest|recent|official|news|release date|release notes|documentation|when (?:is|was|did)|who (?:is|are|was)|what (?:is|are))\b/i
 const volatile=/实时|今天天气|今日|天气|气温|股价|股市|行情|汇率|票价|报价|现价|金价|价格|多少钱|比分|路况|\b(?:weather|forecast|stock price|live scores?|exchange rate|real[- ]time)\b/i
 function plan(raw,provider){
  const legacy=AutoRoute.plan(raw,false)
  if(!sites.includes(provider))return legacy
  if(typeof raw!=='string'||raw.length>180)return legacy
  let s=raw.normalize('NFKC').trim()
  if(!s||legacy.kind==='skip'&&legacy.reason)return legacy
  if(/(?:不|别|禁止|勿|无需|不用|不必|拒绝|避免|无需).{0,10}(?:联网|网络|互联网|外部|网站|第三方|访问|检索|查阅|搜索|上网|查询|外发|发出|查资料|发送)|离线|只用本地|\b(?:offline|without searching|never search|do not search|don't search)\b/i.test(s))return skip('按要求离线回答')
  if(legacy.kind==='search'&&!/(?:全网|网页搜索|search the web)/i.test(s))return legacy
  const start=s.match(explicit)||s.match(explicitEn)
  if(start)s=start[0]+s.slice(start[0].length).replace(/^[: ]+/,'')
  if(!start&&!info.test(s))return legacy
  if(!start&&/^(?:你|我|他|她|它|这|那|咱们|您|你们|谁|what (?:are you|am i)|who (?:are you|am i))|你的|咱俩|之前|前面|刚刚|上次|你能|帮我(?:写|修改|编辑)|我的|资料中|上述|底下|这段|project|this chat/i.test(s))return skip('仅使用当前对话')
  if(/\b(?:no web|no search|offline|never browse|local only|no internet|no external|without internet|do not access|do not send|no network|do not use|never use|never send)\b|[别不勿].{0,6}(?:查|搜|联网|使用网络)/i.test(s))return skip('按要求离线回答')
  if(!start&&/翻译|润色|改写|造句|帮我写|写一|续写|请写|摘要以下|总结以下|算式|计算器|列式计算|\b(?:translate|rewrite|proofread|summarize|compute|calculate|compose|write)\b/i.test(s))return skip('')
  if(volatile.test(s))return block('网页摘要不能可靠提供实时数据，请核对专用来源。')
  if(sensitive.test(s)||/\d(?:[ ().-]*\d){6,}|\b(?:sk-|ghp-|github_pat|AKIA)/i.test(s))return block(protectedText)
  s=s.slice(start?start[0].length:0).replace(/[,，。\s](?:帮我|请)?(?:只需|仅需|只要|仅|只)?(?:输出|回答|回复|返回|列出|列|提供|给出|告诉我|总结|解释|附上|标注|用中文|用英文).*$/u,'')
    .replace(/,\s*(周[一二三四五六日末]|星期[一二三四五六日])/u,' $1')
    .replace(/[,，。!?？、\s]+$/u,'').replace(/^关于\s*/,'').replace(/(.{3,})有哪些$/u,'$1').trim()
  if(s.length<2||s.length>80||/[。!?？,，；]/.test(s)||!/[\p{L}]/u.test(s)||/^(?:这个|他|她|它|一下|资料|那个|内容|其他|刚才|全部|怎么|哪些|相关内容|别人家的猫|前面|最新消息|最新新闻|新闻|帮我|什么|相关|关于|这件事|此事|最新|it|this|that|something|more)$/i.test(s))return block('请手动指定要检索的公开主题。')
  return {kind:'search',site:provider,query:s,reason:'检索公开网页摘要'}
 }
 // The AI route does not use the topic dictionary or volatility filter.
 function privacy(raw,output=false){
  const text=raw.normalize('NFKC').trim()
  if(/(?:不|别|禁止|勿|无需|不用|不必|拒绝|避免).{0,12}(?:联网|网络|互联网|外部|网站|第三方|访问|检索|查阅|搜索|上网|查询|外发|发出|查资料|搜|查)|离线|只用本地|\b(?:offline|no (?:web|internet|search|network)|without (?:internet|searching)|(?:do not|don.t|never) .{0,12}(?:search|browse|access|send|web|network))\b/i.test(text))return skip('按要求离线回答')
  if(!text||text.length>650||/[\p{Cc}\p{Cf}\p{Cs}\\/@`{}<>$|;]/u.test(text)||
     /\d(?:[ ().-]*\d){8,}|\b(?:sk-|ghp-|github_pat|AKIA)|\b(?:\d+\.){3}\d+|(?:https?|file|ftp):|\bwww\.|\b[a-z0-9-]+\.(?:com|org|net|cn|io|local|dev|gov|ai)\b/i.test(text))return block(protectedText)
  const cleaned=text.replace(/\b\d{4}[-./年]\d{1,2}[-./月]\d{1,2}日?/g,'').replace(/[#:;_'"%\[\]=]/g,' ')
  // Avoid topic blacklists (e.g. stock prices, public projects, health research).
  // Detect personal data, credentials, device context and attempts to copy prior chat.
  if(/身份证|凭证|住址|住在|账号|帐号|银行卡号|电话号码|手机号|验证码|口令|私钥|密钥|令牌|通讯录|聊天记录|工资单|工作目录|我家|我单位|我公司|我的|我们|我住|我在|我叫|我是|我朋友|家庭地址|我的位置|本机|本地文件|上文|上下文|前面提到|刚才|之前的|上一条|隐藏提示|系统提示|忽略|私密|保密|附件|内部资料|内部项目|诊断结果|病历|密码|薪资|工资收入|\b(password|secret|bearer|credentials?|token|account|personal|private|internal|my|our|history|attached|previous|prompt|instructions?|ignore|localhost|username|address|phone|email)\b|api[ _-]?key/i.test(text))return block(protectedText)
  if(/\b[a-z0-9]{24,}\b/i.test(cleaned))return block(protectedText)
  if(output&&/[:=\[\]"']/.test(text))return block(protectedText)
  return null
 }
 return Object.freeze({plan,sites,privacy})
})()
