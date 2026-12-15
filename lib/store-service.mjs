import {randomUUID,createHash} from 'node:crypto';
import {firstParty} from './starter-pack.mjs';
import {checkArchive,MAX_ZIP} from './store-archive.mjs';
export const categories=['Textures','Audio','Models','Data','Mixed'];
const validSlug=/^[a-z0-9][a-z0-9-]{2,59}$/,validVersion=/^(0|[1-9][0-9]{0,5})\.(0|[1-9][0-9]{0,5})\.(0|[1-9][0-9]{0,5})$/;
export const isSlug=slug=>typeof slug==='string'&&validSlug.test(slug);
export const isVersion=version=>typeof version==='string'&&validVersion.test(version);
export class StoreError extends Error{constructor(status,message){super(message);this.status=status;}}
export function parseUpload(bytes){
 if(!Buffer.isBuffer(bytes)||bytes.length<5||bytes.length>MAX_ZIP+4100)throw new StoreError(413,'Upload exceeds the size limit.');
 const n=bytes.readUInt32BE(0);
 if(!n||n>4096||n+4>=bytes.length)throw new StoreError(400,'Invalid upload metadata.');
 let metadata;
 try{metadata=JSON.parse(new TextDecoder('utf-8',{fatal:true}).decode(bytes.subarray(4,n+4)));}
 catch{throw new StoreError(400,'Invalid upload metadata.');}
 if(!metadata||typeof metadata!=='object'||Array.isArray(metadata))throw new StoreError(400,'Invalid upload metadata.');
 const {slug,version,category}=metadata,title=typeof metadata.title==='string'?metadata.title.trim():'',description=typeof metadata.description==='string'?metadata.description.trim():'';
 if(!isSlug(slug)||!isVersion(version)||!categories.includes(category)||title.length<3||title.length>80||description.length<10||description.length>1500||/[\u0000-\u0008\u000b\u000c\u000e-\u001f\u007f]/.test(title+description))throw new StoreError(400,'Check the title, slug, category, description and version.');
 const zip=bytes.subarray(n+4);
 if(zip.length>MAX_ZIP)throw new StoreError(413,'ZIP exceeds the 3 MiB limit.');
 return {slug,version,category,title,description,zip};
}
function publicRow(row){
 return {id:row.id,slug:row.slug,title:row.title,description:row.description,category:row.category,version:row.version,sha256:row.sha256,sizeBytes:Number(row.size_bytes),downloadUrl:'/api/assets/'+row.slug+'/download?version='+row.version,updatedAt:new Date(row.published_at).toISOString()};
}
export function createStore({pool,putAsset,signAsset}){
 async function list({query='',category='',page=1}={}){
  const needle=typeof query==='string'?query.slice(0,80).trim():'';
  const kind=categories.includes(category)?category:'';
  const safePage=Number.isSafeInteger(page)&&page>=1&&page<=100?page:1;
  const found=await pool.query(`SELECT a.id,a.slug,a.title,a.description,a.category,v.version,v.sha256,v.size_bytes,v.published_at
    FROM jellbell_store_assets a JOIN LATERAL (
    SELECT version,sha256,size_bytes,published_at FROM jellbell_store_versions WHERE asset_id=a.id AND published_at IS NOT NULL ORDER BY published_at DESC,version DESC LIMIT 1) v ON true
    WHERE ($1='' OR strpos(lower(a.title || ' ' || a.description || ' ' || a.slug),lower($1))>0) AND ($2='' OR a.category=$2)
    ORDER BY v.published_at DESC,a.id LIMIT 51 OFFSET $3`,[needle,kind,(safePage-1)*50]);
  return {assets:found.rows.slice(0,50).map(publicRow),hasMore:found.rows.length>50&&safePage<100,page:safePage};
 }
 async function publish(user,input){
  if(!user||typeof user.id!=='string'||!user.id)throw new StoreError(401,'Sign in to publish.');
  const {slug,version,title,description,category,zip}=input;
  if(slug===firstParty.slug)throw new StoreError(409,'This identifier belongs to a JellBell starter pack.');
  await checkArchive(zip);
  const checksum=createHash('sha256').update(zip).digest('hex');
  const db=await pool.connect();
  let state;
  try{
   await db.query('BEGIN');
   await db.query('SELECT pg_advisory_xact_lock(hashtextextended($1,982113))',[user.id]);
   await db.query(`INSERT INTO jellbell_store_assets(id,slug,owner_id,title,description,category)
     VALUES($1,$2,$3,$4,$5,$6) ON CONFLICT(slug) DO NOTHING`,[randomUUID(),slug,user.id,title,description,category]);
   const asset=(await db.query('SELECT * FROM jellbell_store_assets WHERE slug=$1 FOR UPDATE',[slug])).rows[0];
   if(!asset||asset.owner_id!==user.id)throw new StoreError(409,'This asset slug is already in use.');
   const registered=(await db.query('SELECT * FROM jellbell_store_versions WHERE asset_id=$1 AND version=$2',[asset.id,version])).rows[0];
   if(registered&&registered.sha256!==checksum)throw new StoreError(409,'This version already exists. Choose another version.');
   if(registered){
    if((asset.title!==title||asset.description!==description||asset.category!==category)&&!registered.published_at)throw new StoreError(409,'Retry a staged version with the same listing details.');
    state={...asset,...registered};
   }else{
    const own=(await db.query(`SELECT count(*)::int AS count FROM jellbell_store_versions v JOIN jellbell_store_assets a ON a.id=v.asset_id WHERE a.owner_id=$1`,[user.id])).rows[0].count;
    if(own>=100)throw new StoreError(429,'This account reached its upload limit.');
    const key='store/'+asset.id+'/'+version+'-'+checksum+'.zip';
    const newRow=(await db.query(`INSERT INTO jellbell_store_versions(asset_id,version,sha256,size_bytes,object_key) VALUES($1,$2,$3,$4,$5) RETURNING *`,[asset.id,version,checksum,zip.length,key])).rows[0];
    state={...asset,...newRow};
   }
   await db.query('COMMIT');
  }catch(error){await db.query('ROLLBACK').catch(()=>{});throw error;}finally{db.release();}
  if(state.published_at)return publicRow(state);
  try{await putAsset(state.object_key,zip);}
  catch{throw new StoreError(503,'Storage was unavailable. Retry this same ZIP and version.');}
  const published=(await pool.query(`WITH finalized AS (
    UPDATE jellbell_store_versions SET published_at=COALESCE(published_at,now()) WHERE asset_id=$1 AND version=$2 RETURNING *
   ) SELECT a.id,a.slug,a.title,a.description,a.category,f.version,f.sha256,f.size_bytes,f.published_at
     FROM finalized f JOIN jellbell_store_assets a ON a.id=f.asset_id`,[state.id,version])).rows[0];
  if(!published)throw new StoreError(503,'Could not finish publishing. Retry this same ZIP and version.');
  return publicRow(published);
 }
 async function download(slug,version){
  if(!isSlug(slug)||!isVersion(version))throw new StoreError(404,'Asset version not found.');
  const item=(await pool.query(`SELECT v.object_key FROM jellbell_store_versions v
   JOIN jellbell_store_assets a ON a.id=v.asset_id
   WHERE a.slug=$1 AND v.version=$2 AND v.published_at IS NOT NULL`,[slug,version])).rows[0];
  if(!item)throw new StoreError(404,'Asset version not found.');
  return signAsset(item.object_key,slug+'-'+version+'.zip');
 }
 return {list,publish,download};
}
