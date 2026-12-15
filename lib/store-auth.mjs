import { createHash } from "node:crypto";
import { getPool } from "./store-db.mjs";

const handlePattern = /^[a-z0-9_]{3,24}$/;
const credentialCookie = /^(?:(?:__Secure-|__Host-)?(?:neon-auth|better-auth|neon_auth)[.\-_][A-Za-z0-9_.-]{1,120})$/i;

export function authError(status, message) {
  return Object.assign(new Error(message), { status });
}

export function ownOrigin(req, configured = process.env.JELLBELL_ORIGIN) {
  let url;
  try {
    if (configured) url = new URL(configured);
    else if (process.env.VERCEL_URL) url = new URL("https://" + process.env.VERCEL_URL);
    else url = new URL("http://localhost:3000");
  } catch { throw authError(503, "Account service is not configured."); }
  if (url.username || url.password || (url.protocol !== "https:" && url.hostname !== "localhost"))
    throw authError(503, "Account origin is invalid.");
  return url.origin;
}

function verifyOrigin(req, configured) {
  const actual = req.headers?.origin;
  if (typeof actual !== "string" || actual !== ownOrigin(req, configured) ||
      req.headers?.["sec-fetch-site"] === "cross-site")
    throw authError(403, "Open JellBell in your browser and retry from the same site.");
}

function upstreamBase(configured) {
  let url;
  try { url = new URL(configured); } catch { throw authError(503, "Neon Auth is not configured."); }
  if (url.protocol !== "https:" || !url.hostname.endsWith(".neon.tech") || !url.pathname.endsWith("/auth") ||
      url.username || url.password || url.search || url.hash)
    throw authError(503, "Neon Auth configuration is invalid.");
  return url.href.replace(/\/$/, "");
}

function bridgeCookies(header) {
  if (typeof header !== "string" || header.length > 16384) return "";
  return header.split(";").map(part => part.trim()).filter(part => {
    const k = part.indexOf("=");
    return k > 0 && credentialCookie.test(part.slice(0, k)) && !/[\r\n]/.test(part);
  }).join("; ");
}

function localCookies(received) {
  return received.flatMap(line => {
    const segments = line.split(";").map(s => s.trim());
    const name = segments[0]?.split("=")[0];
    if (!name || !credentialCookie.test(name) || /[\r\n]/.test(line)) return [];
    const age = segments.filter(s => /^(?:expires=|max-age=-?\d+$)/i.test(s));
    return [[segments[0], "Path=/", "HttpOnly", "Secure", "SameSite=Lax", ...age].join("; ")];
  });
}

function checkedIdentity(user) {
  if (!user || typeof user.id !== "string" || user.id.length < 1 || user.id.length > 200 ||
      !/^[A-Za-z0-9_.:-]+$/.test(user.id)) throw authError(401, "Sign in to continue.");
  return user;
}

function cleanHandle(s) {
  return typeof s === "string" ? s.trim().toLowerCase() : "";
}

export function authCredentials(raw, signup) {
  if (!raw || typeof raw !== "object" || Array.isArray(raw)) throw authError(400, "Enter your email and password.");
  const email = typeof raw.email === "string" ? raw.email.trim().toLowerCase() : "";
  const password = raw.password;
  if (email.length > 254 || !/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(email) ||
      typeof password !== "string" || password.length < (signup ? 10 : 1) || password.length > 128)
    throw authError(400, signup ? "Use a valid email and a password of at least 10 characters." : "Enter a valid email and password.");
  if (!signup) return { email, password };
  const username = cleanHandle(raw.username);
  if (!handlePattern.test(username)) throw authError(400, "Use 3–24 letters, numbers, or underscores for your username.");
  return { email, password, name: username };
}

export function createAccountAuth({ fetcher = fetch, pool = () => getPool(), base = () => process.env.NEON_AUTH_BASE_URL,
                                    origin = () => process.env.JELLBELL_ORIGIN } = {}) {
  async function remote(req, method, path, body) {
    const headers = { accept: "application/json", origin: ownOrigin(req, origin()) };
    const cookie = bridgeCookies(req.headers?.cookie);
    if (cookie) headers.cookie = cookie;
    if (body !== undefined) headers["content-type"] = "application/json";
    let response;
    try {
      response = await fetcher(upstreamBase(base()) + path, { method, headers, redirect: "error",
        signal: AbortSignal.timeout(8000), body: body === undefined ? undefined : JSON.stringify(body) });
    } catch (e) {
      if (typeof e.status === "number") throw e;
      throw authError(503, "Neon Auth is temporarily unavailable. Try again shortly.");
    }
    const data = await response.json().catch(() => null);
    if (!response.ok) {
      if (response.status === 429) throw authError(429, "Too many account attempts. Try again later.");
      if (path === "/get-session") throw authError(response.status < 500 ? 401 : 503, "Could not verify your sign-in.");
      if (response.status < 500) throw authError(path === "/sign-in/email" ? 401 : 400,
        path === "/sign-in/email" ? "Sign-in failed. Check your email and password, and verify your email if prompted." :
        "Could not complete that account request.");
      throw authError(503, "Neon Auth is temporarily unavailable. Try again shortly.");
    }
    return { data, cookies: localCookies(response.headers.getSetCookie?.() ?? []) };
  }

  async function account(user) {
    const id = checkedIdentity(user).id;
    const db = pool();
    const get = async () => (await db.query("SELECT id, username FROM public.jellbell_accounts WHERE id=$1", [id])).rows[0];
    const old = await get();
    if (old) return old;
    const candidate = cleanHandle(user.name);
    const baseName = handlePattern.test(candidate) ? candidate : "member";
    for (let i = 0; i < 4; i++) {
      const suffix = createHash("sha256").update(id + ":" + i).digest("hex").slice(0, 8);
      const username = i === 0 && baseName !== "member" ? baseName : baseName.slice(0, 15) + "_" + suffix;
      const inserted = (await db.query(
        "INSERT INTO public.jellbell_accounts (id,username) VALUES ($1,$2) ON CONFLICT DO NOTHING RETURNING id,username",
        [id, username])).rows[0];
      if (inserted) return inserted;
      const concurrent = await get();
      if (concurrent) return concurrent;
    }
    throw authError(409, "That account could not be assigned a handle yet.");
  }

  return {
    async requireUser(req) {
      if (!["GET", "HEAD", "OPTIONS"].includes(req.method)) verifyOrigin(req, origin());
      if (!bridgeCookies(req.headers?.cookie)) throw authError(401, "Sign in to continue.");
      const { data } = await remote(req, "GET", "/get-session");
      return await account(checkedIdentity(data?.user));
    },
    async sign(req, signup, raw) {
      verifyOrigin(req, origin());
      const creds = authCredentials(raw, signup);
      if (signup && (await pool().query("SELECT 1 FROM public.jellbell_accounts WHERE username=$1", [creds.name])).rowCount)
        throw authError(409, "That username is already taken.");
      const response = await remote(req, "POST", signup ? "/sign-up/email" : "/sign-in/email", creds);
      if (!response.cookies.length) return { account: null, actionRequired: true, cookies: [] };
      return { account: await account(checkedIdentity(response.data?.user)), actionRequired: false, cookies: response.cookies };
    },
    async signOut(req) {
      verifyOrigin(req, origin());
      const cookie = bridgeCookies(req.headers?.cookie);
      if (!cookie) return [];
      const result = await remote(req, "POST", "/sign-out", {});
      return [...result.cookies, ...cookie.split(";").map(x =>
        x.trim().split("=")[0] + "=; Path=/; HttpOnly; Secure; SameSite=Lax; Max-Age=0")];
    },
  };
}

const auth = createAccountAuth();
export const { requireUser, sign, signOut } = auth;
