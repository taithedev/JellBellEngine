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
function card(asset){
 const node=element('article','','card');
 node.append(element('p',asset.category,'eyebrow'),element('h3',asset.title),element('p',asset.description));
 const meta=element('div','','details');
 meta.append(element('div','v'+asset.version+' · '+readable(asset.sizeBytes)),element('code','SHA-256: '+asset.sha256));
 node.append(meta);
 const link=element('a','Download ZIP','cta');
 const expected='/api/assets/'+asset.slug+'/download?version='+asset.version;
 if(/^[a-z0-9][a-z0-9-]{2,59}$/.test(asset.slug)&&/^\d{1,6}\.\d{1,6}\.\d{1,6}$/.test(asset.version)&&asset.downloadUrl===expected){link.href=expected;node.append(link);}
 return node;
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
  page=data.page;catalog.replaceChildren(...data.assets.map(card));
  status.textContent=data.assets.length?(data.assets.length+' '+(data.assets.length===1?'asset':'assets')+' on page '+page+'.'):(q||category?'No assets match those filters.':'No published assets yet.');
  $('prev').hidden=page<=1;$('more').hidden=!data.hasMore;
 }catch(error){if(!current.signal.aborted){catalog.replaceChildren();status.textContent=error.message+' Use Search to retry.';}}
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
