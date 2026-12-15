import { authError, requireUser, sign, signOut } from "../lib/store-auth.mjs";

function json(res, code, value) { res.status(code).json(value); }
function respondCookies(res, cookies) { if (cookies.length) res.setHeader("Set-Cookie", cookies); }
function jsonInput(req) {
  if (!/^application\/json(?:;|$)/i.test(req.headers["content-type"] ?? ""))
    throw authError(415, "Send account information as JSON.");
  if (Number(req.headers["content-length"] ?? 0) > 2048) throw authError(413, "Account request is too large.");
  let body = req.body;
  if (typeof body === "string" || Buffer.isBuffer(body)) {
    if (Buffer.byteLength(body) > 2048) throw authError(413, "Account request is too large.");
    try { body = JSON.parse(body.toString()); } catch { throw authError(400, "Invalid account request."); }
  }
  if (body !== undefined && Buffer.byteLength(JSON.stringify(body)) > 2048)
    throw authError(413, "Account request is too large.");
  return body;
}
export default async function handler(req, res) {
  res.setHeader("Cache-Control", "private, no-store");
  res.setHeader("X-Content-Type-Options", "nosniff");
  const action = req.query?.action;
  try {
    if (action === "me" && req.method === "GET") {
      const user = await requireUser(req);
      return json(res, 200, { user, account: user });
    }
    if (req.method === "POST" && (action === "signup" || action === "login")) {
      const result = await sign(req, action === "signup", jsonInput(req));
      respondCookies(res, result.cookies);
      return json(res, 200, { user: result.account, account: result.account, actionRequired: result.actionRequired });
    }
    if (action === "logout" && req.method === "POST") {
      respondCookies(res, await signOut(req));
      return json(res, 200, { ok: true });
    }
    if (["me", "signup", "login", "logout"].includes(action)) {
      res.setHeader("Allow", action === "me" ? "GET" : "POST");
      return json(res, 405, { error: "Not allowed." });
    }
    return json(res, 404, { error: "Unknown account endpoint." });
  } catch (error) {
    const code = Number.isInteger(error.status) && error.status >= 400 && error.status <= 599 ? error.status : 500;
    return json(res, code, { error: code === 500 ? "Account service error." : error.message });
  }
}
