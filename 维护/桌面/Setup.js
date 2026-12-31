const modelDialog=$('modelDialog')
function describeInstall(){
 const key=$('installKey').value
 const present=installed?.[key],gpu=installed?.cuda
 for(const name of ['IQ2','Q4','cuda']){
  const node=$(name+'State')
  node.textContent=installed?(installed[name]?'已就绪':name==='cuda'?'需安装':'未安装'):'检查中'
  node.style.color=installed?.[name]?'var(--good)':'var(--muted)'
 }
 $('sourceRow').hidden=!!present
 $('cudaTerms').hidden=!!gpu
 const local=$('installSource').value==='folder'
 const need=key==='IQ2'?'24.10':'35.87'
 $('setupInfo').textContent=present?'文件已就位。在对话中切换模型会重新加载权重。':
  (local?'从同一文件夹复制两个原名分片。':'下载 AtomicChat 的 GGUF 分片，可停止后续传。')+
  '请预留 '+need+' GB 和额外运行空间。完成后自动校验 SHA-256。'
 $('beginSetup').textContent=present&&gpu?'使用 '+key:local&&!present?'选择文件夹并安装':'开始安装'
 $('beginSetup').hidden=installing
 $('beginSetup').disabled=!installed||installing||(!gpu&&!$('cudaConsent').checked)
 $('stopSetup').hidden=!installing
 $('setupClose').disabled=installing
 for(const id of ['installKey','installSource','cudaConsent'])$(id).disabled=installing
}
function setModel(key){
 $('model').value=key
 $('model').dispatchEvent(new Event('change'))
}
function manage(key){
 if(job)return
 $('installKey').value=key
 if(!installing)$('setupProgress').textContent=''
 describeInstall()
 if(!modelDialog.open)modelDialog.showModal()
}
async function inventory(first){
 const config=JSON.parse(await native('inventory'))
 installed=config
 needsSetup=!config.cuda||(!config.IQ2&&!config.Q4)
 if(first){
  if(!config[$('model').value]&&(config.IQ2||config.Q4))setModel(config.IQ2?'IQ2':'Q4')
  if(needsSetup)manage($('model').value)
 }
 describeInstall();statusUI()
}
$('modelManager').onclick=()=>{manage($('model').value);inventory(false).catch(e=>$('setupProgress').textContent=e.message)}
$('model').addEventListener('change',()=>{if(installed&&!installed[$('model').value]&&!installing)manage($('model').value)})
for(const k of ['installKey','installSource','cudaConsent'])$(k).onchange=describeInstall
$('setupClose').onclick=()=>{
 modelDialog.close()
 if(installed&&!installed[$('model').value]&&!needsSetup)setModel(installed.IQ2?'IQ2':'Q4')
}
modelDialog.oncancel=e=>{e.preventDefault();if(!installing)$('setupClose').click()}
$('licenseText').onclick=async()=>{$('legalBody').textContent=await native('license');$('legal').showModal()}
window.chrome.webview.addEventListener('message',e=>{
 if(installing&&typeof e.data==='string'&&e.data.startsWith('progress\n'))$('setupProgress').textContent=e.data.slice(9)
})
$('stopSetup').onclick=()=>{
 $('stopSetup').disabled=true
 $('setupProgress').textContent='正在停止…'
 native('cancelInstall').catch(e=>$('setupProgress').textContent=e.message)
}
$('beginSetup').onclick=async()=>{
 const key=$('installKey').value
 if(installing||!installed||(!installed.cuda&&!$('cudaConsent').checked))return
 if(installed[key]&&installed.cuda){setModel(key);modelDialog.close();return}
 installing=true;$('stopSetup').disabled=false
 $('setupProgress').textContent='正在准备…'
 statusUI();describeInstall()
 try{
  const result=await native('install',key+'|'+$('installSource').value+'|'+($('cudaConsent').checked?'yes':'no'))
  await inventory(false)
  if(installed[key]&&installed.cuda){setModel(key);modelDialog.close();notice(result);poll()}
  else $('setupProgress').textContent=result
 }catch(e){
  $('setupProgress').textContent=e.message
  await inventory(false).catch(()=>{})
 }finally{installing=false;describeInstall();statusUI()}
}
inventory(true).catch(e=>{problem=e.message;statusUI()})
