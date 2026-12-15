import {firstParty} from '../lib/starter-pack.mjs';
import {method,noStore,report,storeHandlers} from '../lib/store-http.mjs';
export default async function handler(req,res){
 noStore(res);
 if(!method(req,res,'GET'))return;
 try{
  const {q,category,page}=req.query||{};
  const result=await storeHandlers().list({query:q,category,page:typeof page==='string'?Number(page):1});
  const search=typeof q==='string'?q.trim().slice(0,80).toLowerCase():'';
  if(result.page===1&&(!category||category===firstParty.category)&&
     (!search||[firstParty.title,firstParty.description,firstParty.slug,firstParty.publisher].join(' ').toLowerCase().includes(search)))
      result.assets.unshift(firstParty);
  res.status(200).json(result);
 }catch(error){report(res,error);}
}
