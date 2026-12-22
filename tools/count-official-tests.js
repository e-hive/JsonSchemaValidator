// Counts the official JSON Schema test data. Reads data only.
// Usage: node tools/count-official-tests.js tests/JSON-Schema-Test-Suite
const fs = require("fs"), path = require("path");
const root = process.argv[2];
const dialects = [3, 4, 6, 7, 2019, 2020];
// The algorithm from validation/README.md, "Compatibility matching".
function isCompatible(compatibility, v) {
  if (compatibility === undefined) return true;
  let isValid = true;
  for (const raw of String(compatibility).split(",")) {
    const c = raw.trim();
    const op = c.startsWith("<=") ? "<=" : c.startsWith("=") ? "=" : "";
    const version = Number(c.slice(op.length));
    if (op === "") isValid = v >= version; else if (op === "<=") isValid = v <= version; else isValid = v === version;
    if (v <= version) break;
  }
  return isValid;
}
function readCases(file) { return JSON.parse(fs.readFileSync(file, "utf8")).tests; }
function tally(files) {
  const per = Object.fromEntries(dialects.map(d => [d, { cases: 0, tests: 0 }]));
  const tags = {}; let external = 0;
  for (const f of files) for (const c of readCases(f)) {
    for (const d of dialects) if (isCompatible(c.compatibility, d)) { per[d].cases++; per[d].tests += c.tests.length; }
    if (isCompatible(c.compatibility, 2020)) { for (const t of c.tags || []) tags[t] = (tags[t] || 0) + c.tests.length; if (c.externalSchemas) external += c.tests.length; }
  }
  return { per, tags, external };
}
const top = path.join(root, "validation", "tests");
const list = d => fs.readdirSync(d, { withFileTypes: true }).filter(e => e.isFile() && e.name.endsWith(".json")).map(e => path.join(d, e.name)).sort();
const required = list(top), optional = list(path.join(top, "optional"));
const show = (label, r) => { console.log(label); for (const d of dialects) console.log(`  ${String(d).padEnd(5)} test cases ${String(r.per[d].cases).padStart(5)}   tests ${String(r.per[d].tests).padStart(5)}`); console.log("  2020 tests by tag:", JSON.stringify(r.tags), "| 2020 tests that use externalSchemas:", r.external); };
show(`required: ${required.length} files`, tally(required));
show(`optional: ${optional.length} files`, tally(optional));
console.log("\n2020 tests per required file:");
const rows = required.map(f => [path.basename(f, ".json"), tally([f]).per[2020].tests]).filter(r => r[1] > 0);
console.log(rows.map(r => `${r[0]} ${r[1]}`).join(", "));
console.log("files with 2020 tests:", rows.length, "| total:", rows.reduce((a, r) => a + r[1], 0));
console.log("\n2020 tests per optional file:");
console.log(optional.map(f => `${path.basename(f, ".json")} ${tally([f]).per[2020].tests}`).join(", "));
const withoutFormat = rows.filter(r => !r[0].startsWith("format")).reduce((a, r) => a + r[1], 0);
console.log("\n2020 required tests outside the format files:", withoutFormat);
