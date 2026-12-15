import assert from 'node:assert/strict';
import {test} from 'node:test';
import {deflateRawSync} from 'node:zlib';
import CRC32 from 'crc-32';
import {checkArchive} from '../lib/store-archive.mjs';
import {createStore,parseUpload} from '../lib/store-service.mjs';
function archive(...files){
 const local=[],directory=[];let offset=0;
 for(const [name,data,options={}] of files){
  const label=Buffer.from(name),raw=Buffer.from(data),method=options.deflate?8:0,body=method===8?deflateRawSync(raw):raw;
  const crc=options.crc??(CRC32.buf(raw)>>>0);
  const a=Buffer.alloc(30),b=Buffer.alloc(46);
  a.writeUInt32LE(0x04034b50);a.writeUInt16LE(20,4);a.writeUInt16LE(method,8);a.writeUInt32LE(crc,14);
  a.writeUInt32LE(body.length,18);a.writeUInt32LE(raw.length,22);a.writeUInt16LE(label.length,26);
  b.writeUInt32LE(0x02014b50);b.writeUInt16LE(0x0314,4);b.writeUInt16LE(20,6);b.writeUInt16LE(method,10);b.writeUInt32LE(crc,16);
  b.writeUInt32LE(body.length,20);b.writeUInt32LE(raw.length,24);b.writeUInt16LE(label.length,28);
  b.writeUInt32LE(options.attr??0x81a40000,38);b.writeUInt32LE(offset,42);
  directory.push(b,label);local.push(a,Buffer.from(options.local??name),body);offset+=a.length+label.length+body.length;
 }
 const tail=Buffer.alloc(22);tail.writeUInt32LE(0x06054b50);tail.writeUInt16LE(files.length,8);tail.writeUInt16LE(files.length,10);
 tail.writeUInt32LE(directory.reduce((total,b)=>total+b.length,0),12);tail.writeUInt32LE(offset,16);
 return Buffer.concat([...local,...directory,tail]);
}
const valid=archive(['game/world.json','{"title":"Sunset"}'],['sprites/readme.txt','Texture list',{deflate:true}]);
test('accepts standard structured asset ZIPs',async()=>assert.deepEqual(await checkArchive(valid),{count:2,expanded:30}));
test('rejects unsafe structure, unsupported types, corrupt files and bombs',async()=>{
 const rejects=[
  archive(['../bad.txt','text']),
  archive(['foo.txt','one'],['FOO.txt','two']),
  archive(['dir.txt/readme.txt','one'],['dir.txt','two']),
  archive(['dir/readme.txt','one'],['a.txt','two',{attr:0xa1ff0000}]),
  archive(['CON.txt','text']),
  archive(['asset.js','something']),
  archive(['pack.zip','junk']),
  archive(['foo.txt','text',{crc:1}]),
  archive(['foo.txt','text',{local:'bar.txt'}]),
  archive(['test.png','not a png']),
  archive(['save.txt',Buffer.alloc(1024*1024,65),{deflate:true}]),
  Buffer.concat([valid,Buffer.from('trail')]),
 ];
 for(const bytes of rejects)await assert.rejects(()=>checkArchive(bytes),{name:'Error'});
});
function packet(fields,zip=valid){
 const meta=Buffer.from(JSON.stringify(fields)),header=Buffer.alloc(4);header.writeUInt32BE(meta.length);
 return Buffer.concat([header,meta,zip]);
}
const fields={slug:'sunset-pack',title:'Sunset pack',description:'Textures for your sunset level.',category:'Mixed',version:'1.0.0'};
test('validates bounded upload metadata and ZIP framing',()=>{
 assert.equal(parseUpload(packet(fields)).version,'1.0.0');
 assert.deepEqual(parseUpload(packet(fields)).zip,valid);
 assert.throws(()=>parseUpload(packet({...fields,version:'01.0.0'})),{status:400});
 assert.throws(()=>parseUpload(packet({...fields,slug:'<a>'})),{status:400});
 assert.throws(()=>parseUpload(packet(fields,Buffer.alloc(3*1024*1024+1))),{status:413});
});
function mock(){
 const asset={id:'id',owner_id:'owner',...fields};
 let version,signs=0,puts=0,failPut=false;
 const db={async query(sql,args){
  if(sql.includes('INSERT INTO jellbell_store_assets'))return{rows:[]};
  if(sql.includes('WHERE slug=$1 FOR UPDATE'))return{rows:[asset]};
  if(sql.includes('WHERE asset_id=$1 AND version=$2'))return{rows:version?[version]:[]};
  if(sql.includes('count(*)'))return{rows:[{count:version?1:0}]};
  if(sql.includes('INSERT INTO jellbell_store_versions')){
   version={asset_id:args[0],version:args[1],sha256:args[2],size_bytes:args[3],object_key:args[4],published_at:null};return{rows:[version]};
  }
  return{rows:[]};
 },release(){}};
 const pool={async connect(){return db},async query(sql,args){
  if(sql.includes('WITH finalized')){assert.equal(args[0],'id');version.published_at??=new Date('2026-12-15');return{rows:[{...asset,...version}]};}
  if(sql.includes('v.object_key FROM'))return{rows:version?.published_at?[version]:[]};
  return{rows:version?.published_at?[{...asset,...version}]:[]};
 }};
 const store=createStore({pool,putAsset:async()=>{puts++;if(failPut)throw Error('storage unavailable');},signAsset:async()=>{signs++;return 'https://private.invalid/signed';}});
 return {store,counts:()=>({signs,puts}),failNext(flag){failPut=flag}};
}
test('stage is private until storage succeeds; retries are idempotent; other users cannot overwrite',async()=>{
 const {store,counts,failNext}=mock();
 const owner={id:'owner'},input=parseUpload(packet(fields));
 failNext(true);
 await assert.rejects(()=>store.publish(owner,input),{status:503});
 assert.deepEqual(await store.list(),{assets:[],hasMore:false,page:1});
 await assert.rejects(()=>store.download(fields.slug,fields.version),{status:404});
 await assert.rejects(()=>store.publish({id:'another-user'},input),{status:409});
 failNext(false);
 const result=await store.publish(owner,input);
 assert.equal(result.downloadUrl,'/api/assets/sunset-pack/download?version=1.0.0');
 assert.match(result.sha256,/^[a-f0-9]{64}$/);
 assert.deepEqual(await store.publish(owner,input),result);
 assert.equal((await store.list()).assets.length,1);
 assert.equal(await store.download(fields.slug,fields.version),'https://private.invalid/signed');
 assert.deepEqual(counts(),{puts:2,signs:1});
});
