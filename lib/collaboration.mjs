import { randomUUID } from 'node:crypto';

const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[1-8][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i;
const forbidden = new Set(['__proto__', 'constructor', 'prototype']);
const MAX_BYTES = 1024 * 1024;
const RETAIN = 20;
export class CollaborationError extends Error {
  constructor(status, message, fields={}) { super(message); this.status=status; this.fields=fields; }
}
const fail=(status,message,fields)=>{throw new CollaborationError(status,message,fields);};
const isObject=x=>x!==null && typeof x==='object' && !Array.isArray(x) &&
  (Object.getPrototypeOf(x)===Object.prototype||Object.getPrototypeOf(x)===null);
const cleanString=s=>s.isWellFormed?.()!==false&&!s.includes('\0');
export function snapshotJson(value) {
  if(!isObject(value))fail(400,'snapshot must be a JSON object.');
  const stack=[[value,0]];
  let total=0, bytes=0;
  while(stack.length) {
    const [node,depth]=stack.pop();
    if(++total>50000||depth>25)fail(400,'Snapshot has too many fields or nested levels.');
    if(node===null||typeof node==='boolean')continue;
    if(typeof node==='number'&&Number.isFinite(node))continue;
    if(typeof node==='string') {
      if(!cleanString(node)) fail(400,'Snapshot contains invalid text.');
      bytes+=Buffer.byteLength(node); if(bytes>MAX_BYTES)fail(413,'Snapshot must be at most 1 MiB.');
      continue;
    }
    if(Array.isArray(node)){for(const child of node)stack.push([child,depth+1]);continue;}
    if(isObject(node)){
      for(const [key,child] of Object.entries(node)){
        if(forbidden.has(key)||!cleanString(key))fail(400,'Snapshot contains an invalid field name.');
        bytes+=Buffer.byteLength(key); if(bytes>MAX_BYTES)fail(413,'Snapshot must be at most 1 MiB.');
        stack.push([child,depth+1]);
      }
      continue;
    }
    fail(400,'Snapshot must contain JSON values only.');
  }
  const json=JSON.stringify(value);
  if(Buffer.byteLength(json)>MAX_BYTES)fail(413,'Snapshot must be at most 1 MiB.');
  return json;
}
const project=(row)=>({id:row.id,name:row.name,role:row.role,revision:row.revision,updatedAt:row.updated_at});
const rev=n=>Number.isSafeInteger(n)&&n>0&&n<2147483647;
function idOf(id){if(typeof id!=='string'||!UUID.test(id))fail(400,'Valid project ID required.');return id;}
const access = `
  FROM jb_collab_projects p
  LEFT JOIN jb_collab_members m ON m.project_id=p.id AND m.account_id=$1
  WHERE (p.owner_id=$1 OR m.account_id IS NOT NULL)`;
const selection = `p.id,p.name,p.revision,p.updated_at,CASE WHEN p.owner_id=$1 THEN 'owner' ELSE m.role END AS role`;

export function createCollaboration({query,findAccount}) {
  const one=async(sql,args)=>(await query(sql,args))[0];
  const meta=async(actor,id)=>one(`SELECT ${selection} ${access} AND p.id=$2`,[actor,id]);
  async function mustAccess(actor,id) {
    const row=await meta(actor,id);
    if(!row)fail(404,'Project not found.');
    return row;
  }
  async function owner(actor,id) {
    const row=await mustAccess(actor,id);
    if(row.role!=='owner')fail(403,'Only the project owner can manage members.');
  }
  return {
    async list(actor){
      return {projects:(await query(`SELECT ${selection} ${access} ORDER BY p.updated_at DESC,p.id LIMIT 200`,[actor])).map(project)};
    },
    async create(actor,body) {
      const name=typeof body?.name==='string'?body.name.trim():'';
      if(!name||name.length>100||!cleanString(name)||/[\p{Cc}]/u.test(name))fail(400,'Project name must be 1–100 printable characters.');
      const json=snapshotJson(body.snapshot);
      const row=await one(`
        WITH added AS (
          INSERT INTO jb_collab_projects(id,owner_id,name) VALUES($2,$1,$3)
          RETURNING id,name,revision,updated_at
        ), first_snapshot AS (
          INSERT INTO jb_collab_snapshots(project_id,revision,snapshot)
          SELECT id,revision,$4::jsonb FROM added RETURNING project_id
        )
        SELECT added.*,'owner' AS role FROM added JOIN first_snapshot ON first_snapshot.project_id=added.id`,
        [actor,randomUUID(),name,json]);
      return {project:project(row),snapshot:body.snapshot};
    },
    async get(actor,id,revision) {
      idOf(id);
      if(revision!==undefined&&!rev(revision))fail(400,'Invalid revision.');
      const row=await one(`
        SELECT ${selection}, s.snapshot, s.revision AS snapshot_revision

          FROM jb_collab_projects p
          LEFT JOIN jb_collab_members m ON m.project_id=p.id AND m.account_id=$1
          JOIN jb_collab_snapshots s ON s.project_id=p.id AND s.revision=COALESCE($3::integer,p.revision)
          WHERE p.id=$2 AND (p.owner_id=$1 OR m.account_id IS NOT NULL)`,[actor,id,revision??null]);
      if(!row)fail(404,'Project or snapshot not found.');
      return {project:project(row),snapshot:row.snapshot,snapshotRevision:row.snapshot_revision};
    },
    async history(actor,id) {
      idOf(id);
      await mustAccess(actor,id);
      const revisions=await query(`
        SELECT s.revision,s.authored_at AS "authoredAt"
        FROM jb_collab_snapshots s JOIN jb_collab_projects p ON p.id=s.project_id
        WHERE p.id=$2 AND (p.owner_id=$1 OR EXISTS(
          SELECT 1 FROM jb_collab_members m WHERE m.project_id=p.id AND m.account_id=$1
        )) ORDER BY s.revision DESC LIMIT ${RETAIN}`,[actor,id]);
      return {revisions};
    },
    async save(actor,id,body) {
      idOf(id);
      if(!rev(body?.expectedRevision))fail(400,'Positive expectedRevision required.');
      const json=snapshotJson(body.snapshot);
      const row=await one(`
        WITH changed AS (
          UPDATE jb_collab_projects p SET revision=p.revision+1,updated_at=now()
          WHERE p.id=$2 AND p.revision=$3 AND (p.owner_id=$1 OR EXISTS(
            SELECT 1 FROM jb_collab_members m
            WHERE m.project_id=p.id AND m.account_id=$1 AND m.role='editor'))
          RETURNING p.id,p.name,p.revision,p.updated_at,p.owner_id
        ), recorded AS (
          INSERT INTO jb_collab_snapshots(project_id,revision,snapshot)
          SELECT id,revision,$4::jsonb FROM changed RETURNING project_id
        ), pruned AS (
          DELETE FROM jb_collab_snapshots s USING changed c
          WHERE s.project_id=c.id AND s.revision<=c.revision-${RETAIN}
        )
        SELECT changed.*,CASE WHEN changed.owner_id=$1 THEN 'owner' ELSE 'editor' END AS role
        FROM changed JOIN recorded ON recorded.project_id=changed.id`,[actor,id,body.expectedRevision,json]);
      if(row)return {project:project(row)};
      const existing=await mustAccess(actor,id);
      if(existing.role==='viewer')fail(403,'Viewers cannot save changes.');
      fail(409,'Project changed. Reload the newest revision before saving.',{revision:existing.revision});
    },
    async members(actor,id) {
      idOf(id);await owner(actor,id);
      return {members:await query(`
        SELECT m.username_snapshot AS username,m.role
        FROM jb_collab_members m JOIN jb_collab_projects p ON p.id=m.project_id
        WHERE m.project_id=$2 AND p.owner_id=$1 ORDER BY lower(m.username_snapshot)`,[actor,id])};
    },
    async setMember(actor,id,body) {
      idOf(id);await owner(actor,id);
      const username=typeof body?.username==='string'?body.username.trim().toLowerCase():'';
      if(!/^[a-z0-9_]{3,24}$/.test(username))fail(400,'Existing username required.');
      if(!['viewer','editor'].includes(body.role))fail(400,'Choose viewer or editor.');
      const account=await findAccount(username);
      if(!account)fail(404,'Account not found.');
      if(String(account.id)===actor)fail(400,'Owner role cannot be changed.');
      const member=await one(`
        INSERT INTO jb_collab_members(project_id,account_id,username_snapshot,role)
        SELECT id,$3,$4,$5 FROM jb_collab_projects WHERE id=$2 AND owner_id=$1
        ON CONFLICT(project_id,account_id) DO UPDATE SET
          username_snapshot=excluded.username_snapshot,role=excluded.role
        RETURNING username_snapshot AS username,role`,[actor,id,String(account.id),account.username,body.role]);
      if(!member)fail(404,'Project not found.');
      return {member};
    }
  };
}
