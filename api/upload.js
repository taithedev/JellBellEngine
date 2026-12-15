import {requireUser} from '../lib/store-auth.mjs';
import {bodyBytes,method,noStore,report,requireSameOrigin,storeHandlers} from '../lib/store-http.mjs';
import {parseUpload} from '../lib/store-service.mjs';
export default async function handler(req,res){
 noStore(res);
 if(!method(req,res,'POST'))return;
 try{
  requireSameOrigin(req);
  const user=await requireUser(req);
  const payload=parseUpload(await bodyBytes(req));
  res.status(201).json({asset:await storeHandlers().publish(user,payload)});
 }catch(error){report(res,error);}
}
