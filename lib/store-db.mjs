import pg from 'pg';
let pool;
export function getPool(){
  if(!process.env.DATABASE_URL)throw Error('DATABASE_URL is required');
  return pool??=new pg.Pool({connectionString:process.env.DATABASE_URL,max:4,connectionTimeoutMillis:5000,idleTimeoutMillis:10000});
}
