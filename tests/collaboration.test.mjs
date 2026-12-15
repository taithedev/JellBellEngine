import test from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { createCollaboration, snapshotJson } from '../lib/collaboration.mjs';
import { collaborationHandler } from '../lib/collaboration-http.mjs';

test('rejects malformed, deep, unsupported and overlarge snapshot payloads',()=>{
  assert.equal(snapshotJson({scene:{objects:[]}}),'{"scene":{"objects":[]}}');
  for(const invalid of [null,[],new Date(),{x:NaN},JSON.parse('{"__proto__":{"danger":true}}'),{x:'bad\0value'}])
    assert.throws(()=>snapshotJson(invalid),{status:400});
  let tree={};
  for(let i=0;i<30;i++) tree={tree};
  assert.throws(()=>snapshotJson(tree),{status:400});
  assert.throws(()=>snapshotJson({text:'x'.repeat(1024*1024+1)}),{status:413});
});

test('PostgreSQL migration + HTTP: authorization, compare-and-save, revision history',async t=>{
  const {PGlite}=await import(process.env.PGLITE_ENTRY||'@electric-sql/pglite');
  const db=new PGlite();
  t.after(()=>db.close());
  await db.exec(`
    CREATE TABLE public.jellbell_accounts(id text PRIMARY KEY,username text UNIQUE NOT NULL);
    INSERT INTO public.jellbell_accounts VALUES ('acc1','owner'),('acc2','editor'),('acc3','viewer'),('acc4','outsider');
  `);
  const migration=await readFile(new URL('../migrations/001_collaboration.sql',import.meta.url),'utf8');
  await db.exec(migration);
  const query=async(sql,params)=>(await db.query(sql,params)).rows;
  const service=createCollaboration({query,findAccount:async name=>(await query(
    'SELECT id,username FROM public.jellbell_accounts WHERE username=$1',[name]))[0]});
  const handler=collaborationHandler({requireUser:async req=>{
    if(!req.session)throw Object.assign(new Error('internal detail'),{status:401});
    return {id:req.session};
  },service});
  const visit=async(session,method,route,id,body,extra={})=>{
    let status, result; const headers={};
    const res={setHeader:(k,v)=>{headers[k]=v},status:n=>{status=n;return res;},json:v=>{result=v;}};
    await handler({session,method,query:{route,id,...extra},headers:{'content-type':'application/json'},body},res);
    assert.equal(headers['Cache-Control'],'private, no-store');
    return {status,result};
  };
  const unauth=await visit(null,'GET','projects');assert.equal(unauth.status,401);assert.equal(unauth.result.error,'Sign in required.');
  const created=await visit('acc1','POST','projects',undefined,{name:' Demo ',snapshot:{name:'first',files:{'../../no-exec':'inert text'}}});
  assert.equal(created.status,201);
  const id=created.result.project.id;assert.equal(created.result.project.name,'Demo');assert.equal(created.result.project.revision,1);
  assert.equal((await visit('acc4','GET','project',id)).status,404);
  assert.equal((await visit('acc4','GET','projects')).result.projects.length,0);
  assert.equal((await visit('acc1','PUT','members',id,{username:'missing',role:'editor'})).status,404);
  assert.equal((await visit('acc1','PUT','members',id,{username:'owner',role:'viewer'})).status,400);
  for (const [username,role] of [['EDITOR','editor'],['viewer','viewer']])
    assert.equal((await visit('acc1','PUT','members',id,{username,role})).status,200);
  assert.equal((await visit('acc2','PUT','members',id,{username:'outsider',role:'editor'})).status,403);
  assert.equal((await visit('acc3','GET','project',id)).result.project.role,'viewer');
  assert.equal((await visit('acc3','PUT','project',id,{expectedRevision:1,snapshot:{bad:true}})).status,403);
  assert.equal((await visit('acc2','GET','projects')).result.projects[0].role,'editor');
  const [saveA,saveB]=await Promise.all([1,2].map(n=>visit('acc2','PUT','project',id,{expectedRevision:1,snapshot:{n}})));
  assert.deepEqual([saveA.status,saveB.status].sort(),[200,409]);
  const conflict=saveA.status===409?saveA:saveB;
  assert.equal(conflict.result.revision,2);
  const previous=await visit('acc3','GET','project',id,undefined,{revision:'1'});
  assert.equal(previous.result.snapshot.name,'first');assert.equal(previous.result.snapshotRevision,1);
  assert.equal((await visit('acc4','GET','project',id,undefined,{revision:'1'})).status,404);

  const current=await visit('acc1','GET','project',id);
  for(let i=current.result.project.revision;i<=22;i++){
    const result=await visit('acc1','PUT','project',id,{expectedRevision:i,snapshot:{index:i+1}});
    assert.equal(result.status,200);assert.equal(result.result.project.revision,i+1);
  }
  const history=await visit('acc2','GET','project',id,undefined,{history:'1'});
  assert.equal(history.result.revisions.length,20);
  assert.equal(history.result.revisions[0].revision,23);
  assert.equal(history.result.revisions.at(-1).revision,4);
  assert.equal((await visit('acc2','GET','project',id,undefined,{revision:'3'})).status,404);
  assert.equal((await visit('acc1','GET','members',id)).result.members.length,2);
  assert.equal((await visit('acc1','PUT','members',id,{username:'editor',role:'viewer'})).status,200);
  assert.equal((await visit('acc2','PUT','project',id,{expectedRevision:23,snapshot:{never:'write'}})).status,403);
});
