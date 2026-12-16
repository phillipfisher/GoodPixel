import fs from "fs";
import Arweave from "arweave";
const ar = Arweave.init({});
const ids = ["iXgUk1FxUhiVKAB2A8g0kajwfUUZVrK5voDVCf7Y_mo","YNgx13QMMUX2tvZfZzJXneQ7vbTtyJIj02wGV-rggVw"];
for (const id of ids) {
  const r = await fetch("https://arweave.net/tx/"+id); const txt = await r.text();
  console.log(id, r.status, txt.length);
  const j = JSON.parse(txt);
  console.log("format", j.format, "data_size", j.data_size, "data len", (j.data||"").length, "ownerlen", Buffer.from(j.owner,"base64url").length);
  const d = await fetch("https://arweave.net/raw/"+id); const buf = Buffer.from(await d.arrayBuffer());
  console.log("raw", d.status, buf.length);
  const st = await fetch("https://arweave.net/tx/"+id+"/status"); console.log("status", st.status, await st.text());
  const tx = ar.transactions.fromRaw(j);
  console.log("verify", await ar.transactions.verify(tx));
  const root = await Arweave.crypto ? null : null;
  fs.writeFileSync(id+".tx.json", txt); fs.writeFileSync(id+".data", buf);
}
