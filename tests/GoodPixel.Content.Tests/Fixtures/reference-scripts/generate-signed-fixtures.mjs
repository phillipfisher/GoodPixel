import fs from "fs";
import Arweave from "arweave";
const ar = Arweave.init({});
const jwk = await ar.wallets.generate();
const addr = await ar.wallets.jwkToAddress(jwk);
const pkg = fs.readFileSync(new URL("../../../../assets/puzzles/beginner.goodpixel", import.meta.url));
const anchor = Buffer.alloc(48, 7).toString("base64url");
async function make(data, tags) {
  const tx = await ar.createTransaction({ data, last_tx: anchor, reward: "123456" }, jwk);
  for (const [k,v] of tags) tx.addTag(k,v);
  await ar.transactions.sign(tx, jwk);
  if (!(await ar.transactions.verify(tx))) throw new Error("verify");
  const j = tx.toJSON(); j.data = "";
  return j;
}
const pid = "a4dce833-501e-4349-afc9-278ad32200d0";
const puzzle = await make(pkg, [["App-Name","GoodPixel"],["GoodPixel-Protocol","1"],["GoodPixel-Type","Puzzle"],["Content-Type","application/zip"],["GoodPixel-Puzzle-Id",pid]]);
const noticeBytes = Buffer.from(JSON.stringify({version:"1.0",puzzleId:pid,action:"retire",sequence:1}));
const notice = await make(noticeBytes, [["App-Name","GoodPixel"],["GoodPixel-Protocol","1"],["GoodPixel-Type","Withdraw"],["Content-Type","application/json"],["GoodPixel-Puzzle-Id",pid]]);
fs.mkdirSync("out", {recursive:true});
fs.writeFileSync("out/arjs-puzzle.tx.json", JSON.stringify(puzzle));
fs.writeFileSync("out/arjs-notice.tx.json", JSON.stringify(notice));
fs.writeFileSync("out/arjs-notice.data", noticeBytes);
fs.writeFileSync("out/arjs-owner.txt", addr);
console.log(addr, puzzle.id, notice.id, puzzle.data_root, puzzle.data_size);
