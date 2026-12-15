import { CollaborationError } from './collaboration.mjs';

const allowed={
  projects:['GET','POST'],
  project:['GET','PUT'],
  members:['GET','PUT']
};
function body(req) {
  const payload=req.body;
  const limit=1024*1024+4096;
  if(Number(req.headers?.['content-length'])>limit||typeof payload==='string'&&Buffer.byteLength(payload)>limit)
    throw new CollaborationError(413,'Request is too large.');
  try {
    const value=typeof payload==='string'?JSON.parse(payload):payload;
    if(!value||typeof value!=='object'||Array.isArray(value)||Buffer.isBuffer(value))throw new Error();
    return value;
  } catch { throw new CollaborationError(400,'A JSON request object is required.'); }
}
export function collaborationHandler({requireUser,service}) {
  return async (req,res)=>{
    res.setHeader('Cache-Control','private, no-store');
    res.setHeader('X-Content-Type-Options','nosniff');
    const out=(status,json)=>res.status(status).json(json);
    try {
      const {route,id,revision,history}=req.query??{};
      if(typeof route!=='string'||!Object.hasOwn(allowed,route))return out(404,{error:'Route not found.'});
      if(!allowed[route].includes(req.method)){
        res.setHeader('Allow',allowed[route].join(', '));return out(405,{error:'Method not allowed.'});
      }
      const user=await requireUser(req);
      if(!user||typeof user.id!=='string'||!user.id)return out(401,{error:'Sign in required.'});
      if(req.method!=='GET'&&!/^application\/json(?:;|$)/i.test(req.headers?.['content-type']??''))
        return out(415,{error:'Use Content-Type: application/json.'});
      if(route==='projects')
        return req.method==='GET'?out(200,await service.list(user.id)):out(201,await service.create(user.id,body(req)));
      if(route==='members')
        return req.method==='GET'?out(200,await service.members(user.id,id)):out(200,await service.setMember(user.id,id,body(req)));
      if(req.method==='PUT')return out(200,await service.save(user.id,id,body(req)));
      if(history==='1')return out(200,await service.history(user.id,id));
      if(revision!==undefined&&(typeof revision!=='string'||!/^\d{1,10}$/.test(revision)))return out(400,{error:'Invalid revision.'});
      return out(200,await service.get(user.id,id,revision===undefined?undefined:Number(revision)));
    } catch(e) {
      if(e instanceof CollaborationError)return out(e.status,{error:e.message,...e.fields});
      if(e?.status===401||e?.status===403)return out(e.status,{error:e.status===401?'Sign in required.':'Access denied.'});
      // Neither the snapshot nor request headers are logged or returned.
      console.error('Collaboration request failed.',e?.code??e?.name??'unknown');
      return out(500,{error:'Collaboration could not finish. Try again.'});
    }
  };
}
