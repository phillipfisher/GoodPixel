import fs from "fs";
import crypto from "crypto";
import Arweave from "arweave";
import deepHash from "arweave/node/lib/deepHash.js";
import * as merkle from "arweave/node/lib/merkle.js";
const dh = deepHash.default ?? deepHash;
const hex = b => Buffer.from(b).toString("hex");
const enc = s => new TextEncoder().encode(s);
const out = {};
out.deep = {
  blob_empty: hex(await dh(new Uint8Array())),
  blob_hello: hex(await dh(enc("hello"))),
  list_empty: hex(await dh([])),
  nested: hex(await dh([enc("a"), [enc("b"), enc("c")], [], new Uint8Array()])),
};
const pattern = n => { const b = new Uint8Array(n); for (let i=0;i<n;i++) b[i] = (i*31+7)%251; return b; };
const K = 1024, M = 256*K;
const sizes = [0,1,32*K,M-1,M,M+1,M+32*K-1,M+32*K,2*M,2*M+1,3*M+100,3*1024*1024+12345,5*1024*1024];
out.roots = {};
for (const n of sizes) {
  const d = pattern(n);
  out.roots[n] = { merkle: hex(await merkle.computeRootHash(d)), chunks: (await merkle.chunkData(d)).map(c=>[c.minByteRange,c.maxByteRange]) };
}
// real tx
const ar = Arweave.init({});
for (const id of ["iXgUk1FxUhiVKAB2A8g0kajwfUUZVrK5voDVCf7Y_mo","YNgx13QMMUX2tvZfZzJXneQ7vbTtyJIj02wGV-rggVw"]) {
  const tx = ar.transactions.fromRaw(JSON.parse(fs.readFileSync(id+".tx.json")));
  const sd = await tx.getSignatureData();
  const data = fs.readFileSync(id+".data");
  out[id] = { sigdata: hex(sd), root: hex(await merkle.computeRootHash(data)), txroot: hex(Buffer.from(tx.data_root,"base64url")) };
}
console.log(JSON.stringify(out,null,1));
