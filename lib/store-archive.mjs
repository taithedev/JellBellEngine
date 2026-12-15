import yauzl from 'yauzl';
import CRC32 from 'crc-32';

export const MAX_ZIP=3*1024*1024;
const MAX_ENTRY=8*1024*1024,MAX_EXPANDED=24*1024*1024,MAX_COUNT=200;
const allowed=new Set(['png','jpg','jpeg','webp','wav','ogg','mp3','glb','obj','json','txt','csv']);
const forbidden=new Set(['con','prn','aux','nul','com0','com1','com2','com3','com4','com5','com6','com7','com8','com9','lpt0','lpt1','lpt2','lpt3','lpt4','lpt5','lpt6','lpt7','lpt8','lpt9']);
export class InvalidArchive extends Error{}
function reject(message){throw new InvalidArchive(message);}
function open(bytes){
 return new Promise((resolve,rejectOpen)=>yauzl.fromBuffer(bytes,{lazyEntries:true,autoClose:false,strictFileNames:true,validateEntrySizes:true},(err,zip)=>err?rejectOpen(err):resolve(zip)));
}
function next(zip){
 return new Promise((resolve,rejectNext)=>{
   const cleanup=()=>{zip.off('error',error);zip.off('entry',entry);zip.off('end',end);};
   const error=e=>{cleanup();rejectNext(e);},entry=e=>{cleanup();resolve(e);},end=()=>{cleanup();resolve(null);};
   zip.once('error',error);zip.once('entry',entry);zip.once('end',end);zip.readEntry();
 });
}
function pathParts(name){
 if(typeof name!=='string'||name.length>200||name.includes('\\')||name.startsWith('/'))reject('Unsafe archive path.');
 const parts=name.replace(/\/$/,'').split('/');
 if(parts.length>8||parts.some(p=>!p||!(/^[0-9A-Za-z_()-][0-9A-Za-z _.()-]{0,79}$/.test(p))||/[ .]$/.test(p)||forbidden.has(p.split('.')[0].toLowerCase())))reject('Unsafe archive path.');
 return parts;
}
function formatInfo(ext,header,size){
 const ascii=(a,b)=>header.toString('ascii',a,b);
 const begins=(...b)=>header.subarray(0,b.length).equals(Buffer.from(b));
 switch(ext){
  case 'png': return begins(137,80,78,71,13,10,26,10);
  case 'jpg': case 'jpeg': return begins(255,216,255);
  case 'webp': return ascii(0,4)==='RIFF'&&ascii(8,12)==='WEBP';
  case 'wav': return ascii(0,4)==='RIFF'&&ascii(8,12)==='WAVE';
  case 'ogg': return ascii(0,4)==='OggS';
  case 'mp3': return ascii(0,3)==='ID3'||(header[0]===255&&(header[1]&224)===224);
  case 'glb': return header.length>=12&&ascii(0,4)==='glTF'&&header.readUInt32LE(4)===2&&header.readUInt32LE(8)===size;
  default: return size>0;
 }
}
export async function checkArchive(bytes){
 if(!Buffer.isBuffer(bytes)||bytes.length<22||bytes.length>MAX_ZIP||bytes.readUInt32LE(0)!==0x04034b50||bytes.readUInt32LE(bytes.length-22)!==0x06054b50)reject('Use a ZIP archive without a comment and under 3 MiB.');
 let zip;
 try{
  zip=await open(bytes);
  if(zip.entryCount===0||zip.entryCount>MAX_COUNT)reject('ZIP must contain 1–200 entries.');
  let declared=0,expanded=0,count=0;
  const entries=new Map(), intervals=[];
  const directoryOffset=bytes.readUInt32LE(bytes.length-6);
  if(directoryOffset>bytes.length-22)reject('Invalid ZIP directory.');

  while(true){
    const entry=await next(zip);
    if(!entry)break;
    const name=entry.fileName,parts=pathParts(name),directory=name.endsWith('/');
    const offset=entry.relativeOffsetOfLocalHeader;
    if(!Number.isSafeInteger(offset)||offset<0||offset+30>directoryOffset||bytes.readUInt32LE(offset)!==0x04034b50)reject('Missing local ZIP header.');
    const fileNameLength=bytes.readUInt16LE(offset+26),extraLength=bytes.readUInt16LE(offset+28),end=offset+30+fileNameLength+extraLength+entry.compressedSize;
    if(end>directoryOffset||!bytes.subarray(offset+30,offset+30+fileNameLength).equals(Buffer.from(name,'ascii'))||
      bytes.readUInt16LE(offset+6)!==entry.generalPurposeBitFlag||bytes.readUInt16LE(offset+8)!==entry.compressionMethod||
      intervals.some(([start,stop])=>offset<stop&&end>start))reject('Conflicting ZIP entry headers.');
    intervals.push([offset,end]);
    const attr=entry.externalFileAttributes>>>0,mode=(attr>>>16)&0xf000;
    if(entry.generalPurposeBitFlag&1||![0,8].includes(entry.compressionMethod))reject('Encrypted or unsupported ZIP entry.');
    if(mode!==0&&mode!==(directory?0x4000:0x8000))reject('ZIP cannot contain links or special files.');
    if(!directory&&(attr&16))reject('Conflicting file and directory metadata.');
    for(let i=1;i<=parts.length;i++){
      const full=parts.slice(0,i).join('/'),fold=full.toLowerCase(),parent=i<parts.length;
      const old=entries.get(fold);
      if(old&&(old.full!==full||(!old.directory&&(parent||directory))||(old.directory&&!parent&&!directory)||(!parent&&old.explicit)))reject('Duplicate or conflicting ZIP paths.');
      if(!old||!parent)entries.set(fold,{full,directory:parent||directory,explicit:!parent});
    }
    if(directory){if(entry.uncompressedSize!==0)reject('Directory entry contains data.');continue;}
    const ext=parts.at(-1).split('.').at(-1).toLowerCase();
    if(!parts.at(-1).includes('.')||!allowed.has(ext))reject('Unsupported file type: '+ext+'. Only game asset formats are accepted.');
    const size=entry.uncompressedSize;
    declared+=size;
    if(size<=0||size>MAX_ENTRY||declared>MAX_EXPANDED||size>Math.max(64*1024,entry.compressedSize*250))reject('Archive expands beyond the allowed bounds.');
    const stream=await new Promise((resolve,rejectOpen)=>zip.openReadStream(entry,(err,stream)=>err?rejectOpen(err):resolve(stream)));
    let read=0,crc=0,header=Buffer.alloc(0);
    const textDecoder=['obj','json','txt','csv'].includes(ext)?new TextDecoder('utf-8',{fatal:true}):null;
    for await(const chunk of stream){
      read+=chunk.length;
      expanded+=chunk.length;
      if(read>MAX_ENTRY||expanded>MAX_EXPANDED||read>size){stream.destroy();reject('Archive expands beyond the allowed bounds.');}
      if(header.length<16)header=Buffer.concat([header,chunk.subarray(0,16-header.length)]);
      if(textDecoder&&textDecoder.decode(chunk,{stream:true}).includes('\0'))reject('Text assets cannot contain binary NUL bytes.');
      crc=CRC32.buf(chunk,crc);
    }
    textDecoder?.decode();
    if(read!==size||(crc>>>0)!==(entry.crc32>>>0)||!formatInfo(ext,header,size))reject('File contents did not match the archive entry.');
    count++;
  }
  if(!count)reject('ZIP must contain at least one game asset.');
  return {count,expanded};
 }catch(error){if(error instanceof InvalidArchive)throw error;throw new InvalidArchive('ZIP is corrupt or includes invalid file data.');}
 finally{zip?.close();}
}
