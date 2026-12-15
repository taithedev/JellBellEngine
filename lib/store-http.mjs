import {getPool} from './store-db.mjs';
import {putAsset,signAsset} from './store-storage.mjs';
import {createStore,StoreError} from './store-service.mjs';
import {MAX_ZIP,InvalidArchive} from './store-archive.mjs';
export const noStore=res=>res.setHeader('Cache-Control','no-store');
export const message=(res,status,error)=>res.status(status).json({error});
export const method=(req,res,expected)=>{
 if(req.method===expected)return true;
 res.setHeader('Allow',expected);message(res,405,'Method not allowed.');return false;
};
export function storeHandlers(){return createStore({pool:getPool(),putAsset,signAsset});}
export function report(res,error){
 if(error instanceof InvalidArchive)return message(res,422,error.message);
 if(Number.isInteger(error?.status)&&error.status>=400&&error.status<600)return message(res,error.status,error.message);
 console.error('JellBell asset request failed:',error?.name||'Error');
 return message(res,503,'The asset store is temporarily unavailable.');
}
export function requireSameOrigin(req){
 const origin=req.headers.origin, host=req.headers.host;
 try{
  const url=new URL(origin);
  const local=!process.env.VERCEL&&url.protocol==='http:'&&['localhost','127.0.0.1','[::1]'].includes(url.hostname);
  if(url.host!==host||(!local&&url.protocol!=='https:'))throw Error();
 }catch{throw new StoreError(403,'Uploads must come from this website.');}
}
export async function bodyBytes(req){
 const max=MAX_ZIP+4100;
 if(req.headers['content-type']?.split(';')[0].trim()!=='application/octet-stream')throw new StoreError(415,'Expected a binary asset upload.');
 if(Number(req.headers['content-length'])>max)throw new StoreError(413,'ZIP exceeds the 3 MiB limit.');
 if(Buffer.isBuffer(req.body)){if(req.body.length>max)throw new StoreError(413,'ZIP exceeds the 3 MiB limit.');return req.body;}
 const chunks=[];
 let length=0;
 for await(const chunk of req){
  length+=chunk.length;
  if(length>max)throw new StoreError(413,'ZIP exceeds the 3 MiB limit.');
  chunks.push(chunk);
 }
 return Buffer.concat(chunks,length);
}
