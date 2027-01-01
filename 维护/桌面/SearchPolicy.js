// Only a fresh send can run the isolated planner. Results cannot call it again.
const SearchPolicy=(()=>{
 const sites={tiago:'Tiago 网页',exa:'Exa 网页'}

 // Parse a request to use the tool separately from its subject. Prefixes
 // are consumed left to right so repeated polite words cannot cause backtracking.
 function intent(raw){
  let s=raw.normalize('NFKC').trim().replace(/[,。.!?、~…\s]+$/u,'')
  if(!s||s.length>180)return null
  if(/^(?:(?:yes|ok|right|sure|please|can you|could you|try)[,\s]+)*(?:look it up|search(?:ing)?(?: for it| it)?|check it|search the web)(?: please)?$/i.test(s))return {bare:true}
  s=s.replace(/^(?:没错|是的|对对|对了?|嗯嗯?|好啊?|行|就是这个|就是它|那|可以)[,\s]*/,'')
  const prefix=/^(?:要不然|要不|那|请你|请|你|您|能不能|可以|能否|能|可不可以|麻烦|帮我|替我|给我|再|去|上网|联网|网上|在网上|到网上|从网上|全网|自己|主动|还是|先|不信|尝试一下|尝试|试试看|试一试|试试|试着|直接|用搜索引擎|用搜索功能)[,\s]*/
  for(let i=0;i<12;i++){
   const m=s.match(prefix)
   if(!m)break
   s=s.slice(m[0].length)
  }
  const verb=s.match(/^(?:搜一搜|搜搜|搜索|搜|查一查|查查|查证|查询|查找|查看|查|核实|找找|找|检索)(?:一下|下)?[,\s:：]*/)
  if(!verb)return null
  const rest=s.slice(verb[0].length).trim()
  const bare=/^(?:看|试试|试试看|它|一下|这个问题|这个话题|这件事|这方面|这个|那首歌|这首歌|相关资料|吧|吗|啊|呗|呢|嘛|呀|行吗|可以吗|好不好|好么|好吗|[, ]){0,16}$/.test(rest)
  if(!bare&&/^(?:查|找|查看)$/.test(verb[0])&&s===raw.trim())return null
  return {bare,rest}
 }
 function followup(raw){return !!intent(raw)?.bare}
 // Only normalize positive requests with no payload. All other privacy checks stand.
 function privacy(raw){
  if(followup(raw))raw=raw.replace(/可不可以|能不能|要不然?|不信|好不好/g,'')
  return WebQuery.privacy(raw)
 }
 function conversational(raw){
  return /^(?:你|您)?(?:怎么|为什么)?(?:还|也|真的|现在|到底)?(?:不能|可以|能|不会|不知道|无法|没法|有没有|没有)(?:自己|主动)?(?:联网|搜索|检索|查询|上网|搜|上网搜索|联网搜索|发起检索)?(?:的能力)?(?:呢|啊|吗|吗啊|么|吧)?[?？。!！]*$/.test(raw.trim())
 }
 function workTitle(raw){
  const s=raw.normalize('NFKC')
  const titles=[...s.matchAll(/《([^《》]{1,55})》/gu)]
  if(titles.length>1)return null
  const match=s.match(/(?:听过|看过|读过|首歌叫|歌曲名是|电影叫|书名是|首歌是|电影是)\s*["“]?([a-z0-9][a-z0-9 .&'’+-]{0,54}|[\p{Script=Han}]{2,20}?)(?=吗|么|吧|[?。!,，”“"]|$)/iu)
  const bare=s.match(/^(?:(?:请|帮我|介绍一下|介绍|查一下|搜索|讲讲|聊聊|关于|说说|搜一下|你知道|你了解|我想了解|歌曲|这首歌|歌名是)\s*){0,4}["“]?([a-z0-9][a-z0-9 .&’+-]{0,53}?)[”"]?\s*(?:(?:这|那)?首歌|歌曲|的?(?:创作背景|背景故事|创作故事|原唱|歌词|歌手|含义|寓意|哪位歌手|这首曲子)|是谁唱|谁唱的|讲的是什么|表达了什么|这部电影|这本书)/i)
  const lead=/首歌|歌曲|创作背景|背景故事|原唱|演唱|歌手|电影|影片|专辑|小说|本书|谁唱/.test(s)&&s.match(/^\s*["“]?([a-z0-9][a-z0-9 .&’+-]{0,53})["”]?\s*(?=[,?!。]|你知道|你了解|你听|讲的|的|这首|是什么|请介绍|介绍|帮我|能不能)/i)
  const name=(titles[0]?.[1]||match?.[1]||bare?.[1]||lead?.[1]||'').trim()
  if(!name||/^(这|那|你|我|他|她|它|什么|哪|一些|一首|该)/.test(name)||WebQuery.privacy(name,true))return null
  if(!/[\p{L}\p{N}]/u.test(name))return null
  const detail=s.match(/创作背景|背景故事|创作故事|作者|谁写的|谁著|原著|原唱|谁唱的|歌手|作词|作曲|导演|主演|上映时间|发行时间|出版时间|出版年份|出版社|剧情|结局|主题曲|表达什么|含义|寓意/)
  const music=/歌曲|歌手|听过|听歌|首歌|谁唱|原唱|歌词|里面的词|\bsong\b/i.test(s)
  const media=music?'歌曲':/电影|影片|导演/.test(s)?'电影':/小说|名著/.test(s)?'小说':''
  const focus=detail?({'谁写的':'作者','谁著':'作者','谁唱的':'原唱','表达什么':'含义'}[detail[0]]||detail[0]):music?'含义':'介绍'
  const query=[name,media,focus].filter(Boolean).join(' ')
  const kind=music?'song':media==='电影'?'film':/小说|书籍|本书|作者|原著|读过/.test(s)?'book':''
  const sourceQuestion=/专访|采访|访谈|自述|亲述|本人|灵感|创作|写作背景|幕后|背景故事|interview|inspiration|behind the/i.test(s)
  const interview=kind&&sourceQuestion&&/[a-z]{2}/i.test(name)?kind:null
  if(music&&/[a-z]{2}/i.test(name)){
   const extras=[name+' songwriter inspiration interview behind the song',name+' original artist soundtrack written by song']
   return {anchor:name,query,extras,music:true,interview}
  }
  return {anchor:name,query,interview}
 }
 function previous(site){
  if(chat.imported)return null
  for(const m of chat.messages.slice(-12).reverse()){
   if(m.role!=='user')continue
   if(m.attachment||!m.content||m.content.length>360)break
   if(conversational(m.content))continue
   if(privacy(m.content))break
   if(followup(m.content))continue
   const title=workTitle(m.content)
   const q=m.searched?.split(' · ').slice(1).join(' · ').trim()
   const usable=q&&m.refs?.length&&q.length<=80&&!WebQuery.privacy(q,true)
   if(title){
    if(usable&&q.toLowerCase().includes(title.anchor.toLowerCase())){
     const old=title.query
     title.query=q
     if(old!==q)title.extras=[]
    }
    return {kind:'search',site,...title,continued:true}
   }
   if(usable)return {kind:'search',site,query:q,continued:true}
   return {kind:'decide',site,topic:m.content}
  }
  return null
 }
 // An artist/author correction is useful only with a subject from this chat.
 function credit(text,site){
  const hit=text.normalize('NFKC').trim().match(/^(?:是|就是|歌手是|原唱是|作者是|导演是)?\s*([a-z0-9][a-z0-9 .&’+-]{0,34}|[\p{Script=Han}]{2,10}?)\s*(唱的|演唱的|写的|执导的|拍的|创作的)[呀吧啊呢]?[。!！?？]*$/iu)
  if(!hit||/^(?:谁|这个|那个|别人|你|他|她|我|朋友|同事|哪位|家人)/.test(hit[1]))return null
  const person=hit[1].trim()
  const prior=previous(site)
  let title=prior?.anchor
  if(!title&&prior?.topic){
   const raw=prior.topic.trim()
   if(/^[a-z0-9][a-z0-9 .&’+-]{1,49}$/i.test(raw)&&!/^(?:yes|ok|no|hi|hello|thanks|thank you)$/i.test(raw))title=raw
  }
  if(!title||WebQuery.privacy(title,true))return null
  if(hit[2].includes('唱')&&prior.anchor&&/ 作者$| 小说 | 电影 | 导演$/.test(prior.query))return null
  const base=prior.anchor?prior.query:title
  const query=person+' '+base
  if(query.length>80||WebQuery.privacy(query,true))return null
  const music=hit[2].includes('唱')&&/[a-z]{2}/i.test(title)
  const extras=music?[person+' '+title+' interview inspiration songwriting',person+' '+title+' original artist soundtrack credits']:[]
  return {kind:'search',site,anchor:title,person,query,continued:true,music,extras,interview:prior.interview}
 }
 // Never forward the planner's malformed output. Rebuild only from eligible user terms.
 function recovery(text,site){
  if(!text||text.length>180||WebQuery.privacy(text))return null
  const rule=WebQuery.plan(text,site)
  if(rule.kind==='search'&&rule.query.length<=80&&!WebQuery.privacy(rule.query,true))
   return {kind:'search',site,query:rule.query}
  return null
 }
 // Extract the public subject before an answer-format instruction. Never
 // use a generated answer as a search string if the local planner goes off format.
 function localTerms(raw,site){
  if(privacy(raw))return null
  let text=raw.normalize('NFKC').trim()
    .replace(/[?!。,;]\s*(?:请|只|给出|要求|用中文|用英文|简要|简短|附|标注|列出|输出|回答|回复|告诉我|不要|注意|尽量|分点|越详细).*$/u,'')
    .replace(/[?!。,;\s]+$/u,'')
    .replace(/^(?:请问|请告诉我|帮我了解一下|帮我了解|给我介绍一下|请介绍一下|介绍一下|我想了解|请介绍|请帮我查一下|麻烦查一下)\s*/u,'')
    .replace(/(?:分别)?(?:是什么|是多少|有哪些|怎么样|如何|吗|呢)$/u,'').trim()
  if(!safe(text)||text.length<2||/[\n,;。!?]|^(?:我的|我们|我家|你自己|我想对|给你|刚才|你的)/.test(text))return null
  const aspects=text.match(/^(.{2,30}?)(开放时间|营业时间|门票|票价|预约方式|预约流程|参数|价格|性能|配置|评测|优缺点|用途|原理|优点|历史|背景|作者|原唱|发行日期|发布日期|创作背景)(?:和|及|与|以及|、)(.{2,24})$/u)
  if(aspects){
   const [,subject,a,b]=aspects
   const name=subject.replace(/的$/,'').trim()
   if(name.length<2)return null
   return {kind:'search',site,query:name+' '+a+' '+b,extras:[name+' '+a,name+' '+b],anchor:name}
  }
  const known=recovery(text,site)||recovery('搜索'+text,site)
  if(known)return known
  if(/天气|气温|报价|行情|价格|汇率|新闻|现价|比分/.test(text))return {kind:'search',site,query:text}
  return null
 }
 function plan(text){
  if(!chat.autoLookup||!text.trim())return {kind:'skip',reason:''}
  if(chat.fileDraft||draftRefs().length)return {kind:'skip',reason:chat.fileDraft?'已附加文件，本轮仅本地回答':'已附加资料，本轮不重复搜索'}
  const rule=privacy(text)
  if(rule)return rule
  const site='tiago',request=intent(text)
  if(request?.bare)return previous(site)||{kind:'clarify',reason:'请补充想搜索的主题。'}
  const addition=credit(text,site)
  if(addition)return addition
  const title=workTitle(text)
  if(title)return {kind:'search',site,...title}
  if(request?.rest){
   const direct=localTerms(request.rest,site)
   if(direct)return direct
  }
  if(/^(?:[a-z0-9 .&’+-]{1,34}|[\u3400-\u9fff]{2,10})(?:唱的|写的|执导的)[。！？]?$/i.test(text.trim()))return {kind:'decide',site}
  return localTerms(text,site)||{kind:'decide',site}
 }
 function update(){
  const active=!!chat.autoLookup,btn=$('findButton')
  btn.classList.toggle('autoOn',active)
  btn.setAttribute('aria-pressed',String(active))
  btn.title=active?'联网搜索已开启，点击关闭。仅本次会话有效。':'点击开启联网搜索，发送后检索公开网页'
  const box=$('autoPreview')
  box.hidden=!active||!input.value.trim()||!!job
  if(box.hidden)return
  const p=plan(input.value)
  const available=p.kind==='decide'||p.kind==='search'
  $('autoDetails').textContent=available?(p.query?'将围绕「'+p.query+'」搜索':p.topic?'将根据上一轮主题拟词，确认后搜索':'发送后自动搜索 · 关键词可能包含提问原文')+(p.interview?' · 通过 Exa 核对公开报道':' · 最多 10 条'):(p.reason||'本轮不联网')
  $('autoDetails').title=$('autoDetails').textContent
  box.classList.toggle('active',available)
 }
 function init(){
  $('findButton').onclick=()=>{
   if(job||readOnly)return
   if(chat.autoLookup)delete chat.autoLookup
   else Object.defineProperty(chat,'autoLookup',{value:true,configurable:true,enumerable:false})
   clear();update();input.focus()
  }
  $('retryLookup').onclick=()=>{if(!job&&chat.autoLookup)generate(false)}
  $('skipLookup').onclick=()=>{if(!job)generate(false,true)}
  clear()
 }
 function clear(){ $('lookupFailure').hidden=true }
 const fold=s=>s.normalize('NFKC').toLowerCase().replace(/[^\p{L}\p{N}]/gu,'')
 const safe=q=>typeof q==='string'&&q.length<=80&&!!fold(q)&&!WebQuery.privacy(q,true)
 function related(q,original){
  const base=fold(original)
  return (q.toLowerCase().match(/[a-z0-9]{2,}|[\u3400-\u9fff]{2,}/g)||[]).some(w=>
    base.includes(w)||(/[\u3400-\u9fff]/.test(w)&&Array.from(w).some((_,i)=>i&&base.includes(w.slice(i-1,i+1)))))
 }
 function dated(q,text){
  const tags=text.match(/今年|去年|明年|\b(?:this|last|next) year\b/gi)||[]
  if(tags.length!==1||/(?:19|20)\d{2}/.test(text))return q
  const year=new Date().getFullYear()+(/去年|last/i.test(tags[0])?-1:/明年|next/i.test(tags[0])?1:0)
  return /(?:19|20)\d{2}/.test(q)?q.replace(/(?:19|20)\d{2}/g,String(year)):String(year)+' '+q.replace(tags[0],'').trim()
 }
 function expand(primary,extras=[]){
  const groups=[]
  function add(q){
   q=q.trim().replace(/\s+/g,' ')
   if(safe(q)&&!groups.some(v=>fold(v)===fold(q)))groups.push(q)
  }
  add(primary)
  for(const word of extras)if(related(word,primary))add(word)
  const variants=[
   [/歌曲|原唱|歌手|创作背景|词曲|专辑/,['创作背景 访谈','发行信息 专辑']],
   [/作者|作品|文学|小说|原著/,['作者 生平 文学研究','作品 背景 出版资料']],
   [/开放|门票|景区|博物馆|旅游/,['官网 参观指南','公告 预约 时间']],
   [/天气|气温|降雨/,['气象台 预报','天气 实况']],
   [/评测|参数|显卡|处理器|性能|对比/,['规格 官方参数','实测 性能 对比']],
   [/文档|编程|报错|配置|代码|安装|api|github|python/i,['官方文档 示例','常见问题 解决方案']],
   [/新闻|进展|最新|近况/,['官方 公告','报道 进展']],
   [/研究|实验|论文|原理/,['论文 研究 综述','原理 实验 数据']]
  ]
  const terms=variants.find(([test])=>test.test(primary))?.[1]||['权威资料 介绍','相关研究 详细资料']
  for(const term of terms)add(primary+' '+term)
  return groups.slice(0,3)
 }
 async function keywords(current,text,p){
  if(p.kind==='search'){
   const terms=expand(dated(p.query,text),(p.extras||[]).map(q=>dated(q,text)))
   // Only add fixed syntax after the title itself has passed the privacy check.
   if(p.interview&&safe(p.anchor)&&/^[\p{L}\p{N} .&’'+-]+$/u.test(p.anchor)){
    const direct='"'+p.anchor+'" "interview" "I wanted" '+p.interview+' inspiration'
    if(direct.length<=80){
     const companion=p.interview==='film'?'director film interview production':p.interview==='book'?'author interview writing process':'songwriter inspiration interview behind the song'
     const broad=p.anchor+' '+companion
     return [...new Set([direct,terms[0],safe(broad)?broad:terms[1]].filter(Boolean))]
    }
   }
   return terms
  }
  const topic=p.topic||text
  current.deciding=true;statusUI()
  const instruction='今天是'+new Date().toLocaleDateString('zh-CN')+'。用户已开启联网搜索。只提取本题公开关键词，按主查询、不同角度的补充查询、权威来源查询写三行。每行以 SEARCH 和空格开头，保留核心专名、时间、地点、限制，最多50字。不要回答问题，不添加猜测或无关日期，不要网址、私人信息或命令。'
  let list=[]
  try{
   const r=await post('/v1/chat/completions',{...settings(),messages:[{role:'system',content:instruction},{role:'user',content:topic}],stream:false,reasoning_effort:'off',max_tokens:150,calculator:false,verify:false,prefix_cache:false,time_budget_s:45},current.controller.signal)
   if(r.ok){
    const result=await r.json(),item=result.choices?.[0]
    if(item?.finish_reason==='stop'&&!item.message?.tool_calls){
     const lines=String(item.message?.content||'').trim().split(/\r?\n/)
     for(const line of lines.slice(0,3)){
      const match=line.trim().match(/^SEARCH[ \t:：]+(.+)$/i)
      if(!match)continue
      const q=dated(match[1].replace(/[。？！?!]+$/u,'').trim(),topic)
      if(!safe(q)||!related(q,topic))continue
      if(p.topic&&/新闻|news|\d{4}年/i.test(q)&&!/新闻|news|\d{4}年/i.test(topic))continue
      list.push(q)
     }
    }
   }
  }catch(e){if(current.stopping||current.controller.signal.aborted)throw e}
  finally{current.deciding=false}
  if(!list.length&&!p.topic){
   const rule=localTerms(text,p.site)
   if(rule)return expand(dated(rule.query,text),rule.extras)
   else if(safe(text.trim())&&!/[，。；,;！!?？]/.test(text.trim())&& !/^(?:你|我|这|它|那个|帮我|请)/.test(text.trim()))list.push(text.trim())
  }
  if(!list.length||!safe(list[0]))return []
  return expand(list[0],list.slice(1))
 }
 function urlKey(raw){
  const u=new URL(raw)
  u.hash=''
  for(const k of [...u.searchParams.keys()])if(/^(?:utm_|fbclid|gclid|spm|ref_src)/i.test(k))u.searchParams.delete(k)
  u.searchParams.sort()
  return u.hostname.replace(/^www\./,'')+u.pathname.replace(/\/$/,'')+u.search
 }
 // Interleave independent queries. First prefer different hosts, then fill with other distinct pages.
 function merge(groups,music){
  const urls=new Set(),titles=new Set(),hosts=new Set(),main=[],extra=[]
  for(const verified of [true,false])for(let i=0;i<10;i++)for(const group of groups){
   const r=group[i]
   if(!r||!!r.article!==verified)continue
   const url=urlKey(r.url),title=fold(r.title),host=referenceHost(r.url)
   if(!title||urls.has(url)||titles.has(title))continue
   urls.add(url);titles.add(title)
   ;(hosts.has(host)?extra:main).push(r);hosts.add(host)
  }
  const all=main.concat(extra)
  if(!music&&!all.some(r=>r.article))return all.slice(0,10)
  const seen=new Set(),best=[],other=[]
  for(const row of all){
   const key=fold(row.snippet).slice(0,65)
   if(seen.has(key)){other.push(row);continue}
   seen.add(key)
   best.push(row)
  }
  function quality(row){
   const s=row.snippet
   const evidence=row.article?25+(/\b(?:I|we)\s+(?:wanted|imagined|wrote|felt|thought|was|had|wished|intended|chose|tried)\b/i.test(s)?12:0):0
   return evidence+(/\b(inspiration|inspired|wrote|writing|songwriter|co-wrote|co-produced|explained|composed|said|we wrote)\b|创作灵感|创作背景|受访|原唱|专访|创作于/i.test(s)?5:0)
     +(/soundtrack|原声|原唱|produced by|released/i.test(s)?2:0)
     +(/interview|专访|访谈/i.test(row.title)?2:0)
     -(/lyrics|歌词|下载|伴奏|翻唱|在线播放|song meaning|fan wiki|song analysis/i.test(row.title)?6:0)
     -(/(^|\.)(fandom|tiktok|youtube|prezi|facebook|instagram)\.com$/.test(referenceHost(row.url))?8:0)
  }
  return best.sort((a,b)=>quality(b)-quality(a)).concat(other).slice(0,10)
 }
 function failure(reason){
  $('lookupMessage').textContent=reason
  $('lookupFailure').hidden=false
  return false
 }
 async function retrieve(current,p){
  if(!p||p.kind==='skip')return true
  if(p.kind==='blocked'||p.kind==='clarify')return failure('未联网 · '+p.reason)
  const m=current.messages.at(-1)
  const stopped=()=>current.stopping||current.controller.signal.aborted
  const queries=await keywords(current,m.content,p)
  if(stopped())return false
  if(!queries.length)return failure('未联网 · 请补充简短的公开搜索主题。')
  if(p.topic){
   const ok=await new Promise(resolve=>{
    popup('确认搜索主题','从上次提问中提取了以下关键词，确认后再联网。','搜索',()=>resolve(true),queries.join('\n'))
    $('dialog').addEventListener('close',()=>resolve(false),{once:true})
   })
   if(!ok||stopped())return false
  }
  const groups=[],errors=[],attempts=[],sources=new Set()
  let site='tiago',rows=[]
  const get=async q=>{
   if(stopped())return []
   current.looking=sites[site]+' · '+q;statusUI()
   try{
    const response=JSON.parse(await native('lookup',site+'|'+q))
    if(stopped())return []
    const matches=response.items.filter(r=>{
     if(!r||typeof r.title!=='string'||typeof r.snippet!=='string'||!r.snippet.trim())return false
     const body=fold(r.title+' '+r.snippet)
     return (!p.anchor||body.includes(fold(p.anchor)))&&(!p.person||body.includes(fold(p.person)))
    })
    const group=safeRefs(matches.map(r=>({...r,source:r.article?'Exa · 文章节选':response.source})))
    if(group.length)sources.add(sites[site])
    return group
   }catch(e){
    errors.push(sites[site]+' · '+(e.message||'检索失败'))
    return []
   }finally{current.looking=''}
  }
  for(const q of queries){
   if(stopped())return false
   attempts.push(q)
   if(p.interview&&attempts.length>1&&!errors.some(msg=>/429|限流|频率受限/.test(msg)))site='tiago'
   const before=errors.length
   let hits=await get(q)
   if(stopped())return false
   // One retry for an interrupted primary lookup only. Do not retry quota failures.
   if(p.interview&&attempts.length===1&&!hits.length&&site==='tiago'&&errors.length>before&&
      /超时|无法读取|HTTP 50[234]/.test(errors.at(-1))){
    hits=await get(q)
    if(stopped())return false
    if(hits.length&&errors.length===before+1)errors.pop()
   }
   if(!hits.length&&site==='tiago'&&(!rows.length||errors.length>before)){
    site='exa';hits=await get(q)
   }
   if(stopped())return false
   groups.push(hits);rows=merge(groups,p.music)
   if(!hits.length&&errors.length>before&&site==='exa'&&!rows.length&&(!p.interview||errors.length>=2))break
   if(!p.interview&&site==='exa'&&attempts.length>=2&&rows.length===10)break
  }
  if(!rows.length)return failure('检索未完成 · '+(errors.join('。')||'没有匹配的公开结果，请补充关键词。'))
  current.decision='联网搜索 · '+attempts.length+' 组关键词 · '+rows.length+' 条来源'+(errors.length?' · 部分请求失败':'')
  const full=rows.filter(x=>x.article).length
  if(p.interview)current.decision+=full?' · '+full+' 条正文节选':' · 仅搜索摘要'
  m.refs=rows;m.queries=attempts;m.searched=[...sources].join(' + ')+' · '+(attempts.find(q=>!q.startsWith('"'))||attempts[0])
  render()
  return true
 }
 return {init,update,plan,retrieve,clear}
})()
