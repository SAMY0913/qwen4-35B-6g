/* Palettes only touch presentation. The serialized version is always the last confirmed choice. */
const Appearance=(()=>{
 const schemes=[
  ['石墨','#ffffff','#242424','#1e1e1e','#eeeeee'],
  ['千问紫','#ffffff','#6856df','#19191d','#b4a6ff'],
  ['雾蓝','#f7faff','#2860b1','#17212e','#82baff'],
  ['青松','#f6faf8','#167454','#172422','#6bd9b2'],
  ['暖沙','#fffaf2','#a1581d','#27231f','#fbb770'],
  ['莓果','#fff9fb','#ac3e69','#281d26','#f295b8']
 ]
 const valid=v=>typeof v==='string'&&/^#[0-9a-f]{6}$/i.test(v)
 const defaults=(mode,i=0)=>{
  const r=schemes[i],j=mode==='dark'?3:1
  return {base:r[j],accent:r[j+1],contrast:50}
 }
 const clean=raw=>Object.fromEntries(['light','dark'].map(m=>{
  const r=raw?.[m],p=defaults(m)
  for(const k of ['base','accent'])if(valid(r?.[k]))p[k]=r[k].toLowerCase()
  if(Number.isInteger(r?.contrast))p.contrast=Math.min(100,Math.max(0,r.contrast))
  return [m,p]
 }))
 const rgb=s=>[1,3,5].map(i=>parseInt(s.slice(i,i+2),16))
 function mix(a,b,t){
  const left=rgb(a),right=rgb(b)
  return '#'+left.map((x,i)=>Math.round(x+(right[i]-x)*t).toString(16).padStart(2,'0')).join('')
 }
 function light(c){
  const v=rgb(c).map(n=>n/255).map(x=>x<=.04045?x/12.92:((x+.055)/1.055)**2.4)
  return v[0]*.2126+v[1]*.7152+v[2]*.0722
 }
 function ratio(a,b){
  const x=light(a)+.05,y=light(b)+.05
  return Math.max(x,y)/Math.min(x,y)
 }
 function inkOn(c){return light(c)>.179?'#000000':'#ffffff'}
 function legible(c,backgrounds,fg,min=4.5){
  let test=c
  for(let i=1;i<=32&&backgrounds.some(bg=>ratio(test,bg)<min);i++)test=mix(c,fg,i/32)
  return test
 }
 function palette({base,accent,contrast}){
  const fg=inkOn(base),dark=fg==='#ffffff',t=contrast/100
  // Keep tinted surfaces on the same side of the text contrast threshold.
  const tone=(c,f)=>{let v=mix(base,c,f);while(f>.001&&ratio(v,fg)<4.6){f/=2;v=mix(base,c,f)}return v}
  const rail=dark?mix(base,'#000000',.12+.26*t):tone(fg,.015+.038*t)
  const surface=dark?tone(fg,.018+.048*t):mix(base,'#ffffff',.42)
  const wash=tone(fg,.028+.065*t)
  const sel=tone(accent,dark?.10+.09*t:.052+.085*t)
  const layers=[base,rail,surface,wash,sel],ink=legible(mix(base,fg,.8+t*.19),layers,fg,6)
  const blue=legible(accent,layers,fg,4.55)
  const violet=legible(accent,[surface,base],fg,3.1)
  return {paper:base,rail,surface,wash,sel,ink,blue,violet,volt:blue,
   line:tone(fg,(dark?.085:.055)+t*(dark?.22:.14)),
   muted:legible(mix(base,fg,.51+t*.21),layers,fg,4.52),
   faint:mix(base,fg,.42+t*.15),oncolor:inkOn(violet),
   good:legible(dark?'#6cdeb5':'#167353',layers,fg),
   accent:legible(dark?'#ff9988':'#b2382c',layers,fg),
   warn:legible(dark?'#ffb580':'#984624',layers,fg)}
 }
 let saved=clean(profile?.appearance),mode=profile?.skin===2&&profile.theme==='dark'?'dark':'light'
 let draft=null,selected=mode
 const dlg=$('appearance')
 function paint(node,p){
  for(const [k,v] of Object.entries(palette(p)))node.style.setProperty('--'+k,v)
 }
 function display(m,p){
  paint(document.documentElement,p);applyTheme(m==='dark')
  document.documentElement.style.colorScheme=inkOn(p.base)==='#ffffff'?'dark':'light'
 }
 function showSaved(){display(mode,saved[mode])}
 function switchTo(m){mode=m;showSaved()}
 function note(err=''){
  $('saveColors').disabled=!!err||readOnly
  $('paletteHint').classList.toggle('invalid',!!err||readOnly)
  $('paletteHint').textContent=err||(readOnly?'当前为只读状态，无法保存配色。':'浅色与深色分开保存。文字和控件会自动适配背景。')
 }
 function refresh(fill=true){
  const p=draft[selected]
  display(selected,p)
  for(const m of ['light','dark']){
   const card=$(m+'Choice')
   card.setAttribute('aria-pressed',String(m===selected))
   paint(card.querySelector('.sample'),draft[m])
  }
  for(const k of ['base','accent']){
   if(fill)$(k+'Hex').value=p[k].toUpperCase()
   $(k+'Pick').value=p[k]
  }
  $('levelValue').textContent=p.contrast
  $('contrastLevel').value=p.contrast
  let name='自定义'
  Array.from($('colorPresets').children).forEach((btn,i)=>{
   const s=defaults(selected,i),hit=p.base===s.base&&p.accent===s.accent
   btn.style.setProperty('--dotColor',s.accent)
   btn.setAttribute('aria-pressed',String(hit));if(hit)name=schemes[i][0]
  })
  $('schemeName').textContent=name
  note()
 }
 function fromInput(){
  const a=$('accentHex').value.trim(),b=$('baseHex').value.trim()
  if(!valid(a)||!valid(b)){note('请输入 # 加六位十六进制颜色值，例如 #245D94。');return false}
  draft[selected]={base:b.toLowerCase(),accent:a.toLowerCase(),contrast:Number($('contrastLevel').value)}
  refresh(false);return true
 }
 for(const m of ['light','dark']){
  const b=node('button','lookOption');b.id=m+'Choice';b.type='button'
  const sample=node('span','sample')
  const rail=node('span','tinyAside')
  rail.append(node('i'),node('i'),node('i'))
  const main=node('span','tinyMain')
  const bubble=node('span','tinyBubble')
  const response=node('span','tinyResponse');response.append(node('i'),node('i'))
  const editor=node('span','tinyEditor');editor.append(node('i'),icon('send'))
  main.append(bubble,response,editor);sample.append(rail,main)
  const title=node('span','lookCaption');title.append(icon(m==='light'?'sun':'moon'),m==='light'?'浅色':'深色',node('i'))
  b.append(sample,title);$('looks').append(b)
  b.onclick=()=>{if(m!==selected&&fromInput()){selected=m;refresh()}}
 }
 schemes.forEach(([name],i)=>{
  const b=node('button','preset');b.title=name;b.setAttribute('aria-label',name)
  b.onclick=()=>{draft[selected]=defaults(selected,i);refresh()}
  $('colorPresets').append(b)
 })
 $('contrastLevel').oninput=fromInput
 for(const k of ['base','accent']){
  $(k+'Pick').oninput=()=>{$(k+'Hex').value=$(k+'Pick').value.toUpperCase();fromInput()}
  $(k+'Hex').oninput=fromInput
 }
 $('settingsButton').onclick=()=>{draft=clean(saved);selected=mode;refresh();dlg.showModal()}
 $('restoreMode').onclick=()=>{draft[selected]=defaults(selected);refresh()}
 const cancel=()=>{draft=null;showSaved();dlg.close()}
 $('cancelColors').onclick=$('closeColors').onclick=cancel
 dlg.oncancel=e=>{e.preventDefault();cancel()}
 $('saveColors').onclick=()=>{
  if(!fromInput()||readOnly)return
  saved=clean(draft);mode=selected;draft=null
  dlg.close();save();input.focus()
 }
 $('theme').onclick=()=>{switchTo(mode==='light'?'dark':'light');save()}
 showSaved()
 return {snapshot:()=>({theme:mode,appearance:clean(saved)}),restore(data){
  if(data.appearance&&typeof data.appearance==='object')saved=clean(data.appearance)
  switchTo(['dark','light'].includes(data.theme)?data.theme:mode)
 }}
})()
