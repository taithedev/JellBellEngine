const $=id=>document.getElementById(id);
const catalog=$('assets'),filters=$('filters'),status=$('catalog-status');
let page=1,request,authMode='login',session=null;
const element=(tag,text,css)=>{const item=document.createElement(tag);if(css)item.className=css;if(text)item.textContent=text;return item};
async function fetchJson(path,{method='GET',body,headers,signal}={}){
 const response=await fetch(path,{method,body,headers,signal,credentials:'same-origin'});
 let data;try{data=await response.json()}catch{throw Error('The store returned an unexpected response. Try again.');}
 if(!response.ok)throw Error(data.error||data.message||'The request failed.');
 return data;
}
const readable=bytes=>bytes>=1024*1024?(bytes/(1024*1024)).toFixed(2)+' MiB':Math.max(1,Math.ceil(bytes/1024))+' KiB';
const categoryStyle={
 Textures:['#303e55','#d5e7ff','M3 3h18v18H3z M3 17l5-5 4 4 3-4 6 6 M9 8h.01'],
 Audio:['#3e3552','#f1ddff','M3 12h2l2-4 3 8 3-12 3 14 2-6h3'],
 Models:['#314742','#d7f6ec','M12 2 21 7v10l-9 5-9-5V7l9-5z M3 7l9 5 9-5 M12 12v10'],
 Data:['#493d2e','#ffedce','M8 5c-3 0-3 2-3 4 0 2-1 3-2 3 1 0 2 1 2 3 0 2 0 4 3 4 M16 5c3 0 3 2 3 4 0 2 1 3 2 3-1 0-2 1-2 3 0 2 0 4-3 4 M10 12h4'],
 Mixed:['#3d414c','#e4ebf7','M4 7h16v13H4z M2 4h20v3H2z M9 11h6']
};
function packageIcon(path){
 const svg=document.createElementNS('http://www.w3.org/2000/svg','svg');
 svg.setAttribute('viewBox','0 0 24 24');svg.setAttribute('aria-hidden','true');
 const line=document.createElementNS('http://www.w3.org/2000/svg','path');line.setAttribute('d',path);svg.append(line);
 return svg;
}
function downloadPath(asset){
 const expected='/api/assets/'+asset.slug+'/download?version='+asset.version;
 return /^[a-z0-9][a-z0-9-]{2,59}$/.test(asset.slug)&&/^\d{1,6}\.\d{1,6}\.\d{1,6}$/.test(asset.version)&&asset.downloadUrl===expected?expected:null;
}
function showPackage(asset){
 const dialog=$('asset-dialog');
 $('asset-dialog-title').textContent=asset.title;
 $('asset-dialog-category').textContent=asset.category+' package';
 $('asset-dialog-description').textContent=asset.description;
 const date=new Date(asset.updatedAt);
 const pairs=[['Version',asset.version],['ZIP size',readable(asset.sizeBytes)],['SHA-256',asset.sha256]];
 if(Number.isFinite(date.valueOf()))pairs.splice(2,0,['Published',new Intl.DateTimeFormat(undefined,{dateStyle:'medium'}).format(date)]);
 $('asset-dialog-metadata').replaceChildren(...pairs.flatMap(([k,v])=>[element('dt',k),element('dd',v)]));
 const link=$('asset-dialog-download'),href=downloadPath(asset);
 link.hidden=!href;if(href)link.href=href;else link.removeAttribute('href');
 if(!dialog.open)dialog.showModal();
}
function card(asset){
 const node=element('article','','card'),body=element('div','','card-body'),cover=element('button','','asset-cover');
 cover.type='button';cover.setAttribute('aria-label','Preview '+asset.title);
 const [back,ink,path]=Object.hasOwn(categoryStyle,asset.category)?categoryStyle[asset.category]:categoryStyle.Mixed;
 cover.style.setProperty('--cover-bg',back);cover.style.setProperty('--cover-ink',ink);
 cover.append(packageIcon(path),element('span',asset.category,'kind-label'));
 cover.addEventListener('click',()=>showPackage(asset));
 const actions=element('div','','card-actions'),details=element('button','Details','secondary');
 details.type='button';details.setAttribute('aria-label','Details for '+asset.title);details.addEventListener('click',()=>showPackage(asset));actions.append(details);
 const href=downloadPath(asset);
 if(href){const link=element('a','Download ZIP','cta');link.href=href;actions.append(link);}
 body.append(element('h3',asset.title),element('p',asset.description,'asset-summary'),element('p','v'+asset.version+' · '+readable(asset.sizeBytes),'asset-meta'),actions);
 node.append(cover,body);
 return node;
}
function emptyCatalog(title,detail){
 const panel=element('div','','empty-catalog');
 panel.append(element('h3',title),element('p',detail));
 catalog.replaceChildren(panel);
}
async function refresh(next=1){
 request?.abort();request=new AbortController();const current=request;
 const form=new FormData(filters),q=String(form.get('query')||'').trim(),category=String(form.get('category')||'');
 const args=new URLSearchParams({page:String(next)});
 if(q)args.set('q',q);if(category)args.set('category',category);
 status.textContent='Loading assets…';$('more').hidden=$('prev').hidden=true;
 try{
  const data=await fetchJson('/api/assets?'+args,{signal:current.signal});
  if(current.signal.aborted)return;
  page=data.page;
  if(data.assets.length)catalog.replaceChildren(...data.assets.map(card));
  else if(q||category)emptyCatalog('Nothing matched','Try a different search term or select All categories.');
  else emptyCatalog('No assets yet','Published packages will appear here. Sign in to publish a package.');
  status.textContent=data.assets.length?(data.assets.length+' '+(data.assets.length===1?'asset':'assets')+' on page '+page+'.'):(q||category?'No assets match those filters.':'No published assets yet.');
  $('prev').hidden=page<=1;$('more').hidden=!data.hasMore;
 }catch(error){if(!current.signal.aborted){emptyCatalog('Could not load the catalog','Check your connection, then use Search to retry.');status.textContent=error.message+' Use Search to retry.';}}
}
filters.addEventListener('submit',event=>{event.preventDefault();refresh(1)});
$('more').addEventListener('click',()=>refresh(page+1));$('prev').addEventListener('click',()=>refresh(page-1));
function setMode(mode){
 const create=mode==='signup';authMode=mode;
 $('login-mode').setAttribute('aria-pressed',String(!create));$('signup-mode').setAttribute('aria-pressed',String(create));
 $('username-label').hidden=!create;const user=$('auth-form').elements.username;
 user.disabled=!create;user.required=create;const pass=$('auth-form').elements.password;
 pass.autocomplete=create?'new-password':'current-password';pass.minLength=create?8:0;
 $('auth-submit').textContent=create?'Create account':'Sign in';
}
$('login-mode').addEventListener('click',()=>setMode('login'));$('signup-mode').addEventListener('click',()=>setMode('signup'));
function authState(user,message=''){
 session=user;
 $('auth').hidden=!!user;$('creator').hidden=!user;
 $('account-status').textContent=message||(user?'Signed in as '+user.username+'.':'Sign in to publish your first asset.');
 $('publish-link').textContent=user?'Publish an asset':'Creator sign-in';
}
async function getSession(){
 try{const data=await fetchJson('/api/auth/me');authState(data.user||data.account||null);}
 catch(error){authState(null,error.message);}
}
$('auth-form').addEventListener('submit',async event=>{
 event.preventDefault();const form=event.currentTarget,submit=$('auth-submit');
 submit.disabled=true;$('account-status').textContent=authMode==='signup'?'Creating your account…':'Signing in…';
 try{
   const payload=Object.fromEntries(new FormData(form).entries());
   const result=await fetchJson('/api/auth/'+authMode,{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(payload)});
   form.reset();await getSession();if(!session&&result?.message)$('account-status').textContent=result.message;
 }catch(error){$('account-status').textContent=error.message;}
 finally{submit.disabled=false;}
});
$('signout').addEventListener('click',async()=>{
 $('signout').disabled=true;
 try{await fetchJson('/api/auth/logout',{method:'POST'});$('upload').reset();$('upload-status').textContent='';authState(null,'Signed out.');}
 catch(error){$('account-status').textContent=error.message;}
 finally{$('signout').disabled=false;}
});
$('upload').addEventListener('submit',async event=>{
 event.preventDefault();
 const form=event.currentTarget,data=new FormData(form),file=data.get('zip'),state=$('upload-status'),button=form.querySelector('[type=submit]');
 if(!(file instanceof File)||!file.size||file.size>3*1024*1024||!/\.zip$/i.test(file.name)){state.textContent='Choose a ZIP file no larger than 3 MiB.';return;}
 data.delete('zip');const meta=new TextEncoder().encode(JSON.stringify(Object.fromEntries(data)));
 if(meta.length>4096){state.textContent='Shorten the description to fit the upload metadata limit.';return;}
 const frame=new ArrayBuffer(4);new DataView(frame).setUint32(0,meta.length);
 button.disabled=true;$('signout').disabled=true;state.textContent='Uploading and checking the archive…';
 try{
  const result=await fetchJson('/api/upload',{method:'POST',headers:{'Content-Type':'application/octet-stream'},body:new Blob([frame,meta,file],{type:'application/octet-stream'})});
  state.textContent=result.asset.title+' v'+result.asset.version+' is published.';
  form.reset();filters.reset();refresh(1);
 }catch(error){state.textContent=error.message;}
 finally{button.disabled=false;$('signout').disabled=false;}
});
refresh();getSession();
