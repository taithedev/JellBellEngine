import test from "node:test";
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import { createHash } from "node:crypto";
import { checkArchive } from "../lib/store-archive.mjs";
import { firstParty, firstPartyPath } from "../lib/starter-pack.mjs";
test("official starter pack matches the catalog", async () => {
  const file = new URL("../public" + firstPartyPath, import.meta.url);
  const zip = await readFile(file);
  await checkArchive(zip);
  assert.equal(zip.byteLength, firstParty.sizeBytes);
  assert.equal(createHash("sha256").update(zip).digest("hex"), firstParty.sha256);
});
