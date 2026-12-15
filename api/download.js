import {firstParty,firstPartyPath} from '../lib/starter-pack.mjs';
import {method,noStore,report,storeHandlers} from '../lib/store-http.mjs';
export default async function handler(req,res){
 noStore(res);
 if(!method(req,res,'GET'))return;
 try{
  const {slug,version}=req.query||{};
  const url=slug===firstParty.slug&&version===firstParty.version?firstPartyPath:await storeHandlers().download(slug,version);
  res.setHeader('Location',url);
  res.status(302).end();
 }catch(error){report(res,error);}
}
