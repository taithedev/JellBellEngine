import { test } from "node:test";
import assert from "node:assert/strict";
import { authCredentials, createAccountAuth } from "../lib/store-auth.mjs";

function fixture() {
  const people = new Map(), calls = [];
  const pool = () => ({ async query(q, p) {
    if (q.startsWith("SELECT id")) return { rows: people.has(p[0]) ? [people.get(p[0])] : [] };
    if (q.startsWith("SELECT 1")) return { rowCount: [...people.values()].filter(x => x.username === p[0]).length };
    if (people.has(p[0]) || [...people.values()].some(x => x.username === p[1])) return { rows: [] };
    const u = {id:p[0],username:p[1]};people.set(u.id,u);return {rows:[u]};
  }});
  const origin = () => "https://store.example.com";
  const base = () => "https://test.neon.tech/db/auth";
  const fetcher = async (url, config) => {
    calls.push({url,config});
    if (url.endsWith("get-session")) return Response.json({ user: {id:"user-1",name:"taitest"} });
    if (url.endsWith("sign-out")) return Response.json({success:true});
    return Response.json({ user: {id:"user-1",name:"taitest"} },
      { headers:{"Set-Cookie":"__Secure-neon-auth.session_token=opaque; Domain=test.neon.tech; Path=/auth; Secure; HttpOnly"}});
  };
  const req = (method, cookie = "") => ({ method, headers: { origin: origin(), cookie }});
  return { auth:createAccountAuth({base,origin,pool,fetcher}), req, calls };
}
test("managed sessions bridge only auth cookies, never expose the token in JSON", async () => {
  const { auth, req, calls } = fixture();
  const login = await auth.sign(req("POST"), false, {email:"User@Example.com",password:"not-a-real-secret"});
  assert.deepEqual(login.account, {id:"user-1",username:"taitest"});
  assert.deepEqual(login.cookies,["__Secure-neon-auth.session_token=opaque; Path=/; HttpOnly; Secure; SameSite=Lax"]);
  assert.equal(JSON.parse(calls[0].config.body).email,"user@example.com");
  const who = await auth.requireUser(req("GET", "__Secure-neon-auth.session_token=opaque; private_other=never_forward"));
  assert.equal(who.username,"taitest");
  assert.equal(calls[1].config.headers.cookie,"__Secure-neon-auth.session_token=opaque");
  assert.match((await auth.signOut(req("POST","__Secure-neon-auth.session_token=opaque")))[0], /Max-Age=0/);
});
test("requires same-origin writes, and rejects anonymous sessions and invalid identities", async () => {
  const { auth, req, calls } = fixture();
  await assert.rejects(auth.requireUser(req("GET")), {status:401});
  await assert.rejects(auth.sign({method:"POST",headers:{origin:"https://other.example"}}, true, {}), {status:403});
  assert.throws(() => authCredentials({email:"u@example.com",password:"short",username:"ok"},true), {status:400});
  assert.equal(calls.length,0);
});
