import { getPool } from '../lib/store-db.mjs';
import { requireUser } from '../lib/store-auth.mjs';
import { createCollaboration } from '../lib/collaboration.mjs';
import { collaborationHandler } from '../lib/collaboration-http.mjs';

async function query(text,params) { const pool=await getPool();return (await pool.query(text,params)).rows; }
const service=createCollaboration({
  query,
  async findAccount(username) {
    return (await query('SELECT id,username FROM public.jellbell_accounts WHERE username=$1 LIMIT 1',[username]))[0]??null;
  }
});
export default collaborationHandler({requireUser,service});
