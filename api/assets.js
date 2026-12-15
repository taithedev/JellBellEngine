import {method,noStore,report,storeHandlers} from '../lib/store-http.mjs';
export default async function handler(req,res){
 noStore(res);
 if(!method(req,res,'GET'))return;
 try{
  const {q,category,page}=req.query||{};
  res.status(200).json(await storeHandlers().list({query:q,category,page:typeof page==='string'?Number(page):1}));
 }catch(error){report(res,error);}
}
