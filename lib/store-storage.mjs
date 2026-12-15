import {S3Client,PutObjectCommand,GetObjectCommand} from '@aws-sdk/client-s3';
import {getSignedUrl} from '@aws-sdk/s3-request-presigner';
let client;
function target(){
 const {STORE_S3_ENDPOINT:endpoint,STORE_S3_REGION:region,STORE_S3_BUCKET:bucket,STORE_S3_ACCESS_KEY_ID:accessKeyId,STORE_S3_SECRET_ACCESS_KEY:secretAccessKey}=process.env;
 if(!endpoint||!region||!bucket||!accessKeyId||!secretAccessKey)throw Error('Private store storage configuration is incomplete');
 const url=new URL(endpoint);
 if(url.protocol!=='https:'||url.username||url.password||url.search||url.hash)throw Error('Invalid HTTPS storage endpoint');
 client??=new S3Client({endpoint,region,forcePathStyle:true,credentials:{accessKeyId,secretAccessKey},requestChecksumCalculation:'WHEN_REQUIRED',responseChecksumValidation:'WHEN_REQUIRED'});
 return {client,bucket};
}
export async function putAsset(key,bytes){
 const {client,bucket}=target();
 await client.send(new PutObjectCommand({Bucket:bucket,Key:key,Body:bytes,ContentType:'application/zip',ContentLength:bytes.length}),{abortSignal:AbortSignal.timeout(12000)});
}
export async function signAsset(key,filename){
 const {client,bucket}=target();
 return getSignedUrl(client,new GetObjectCommand({Bucket:bucket,Key:key,ResponseContentType:'application/zip',ResponseContentDisposition:'attachment; filename="'+filename+'"'}),{expiresIn:120});
}
