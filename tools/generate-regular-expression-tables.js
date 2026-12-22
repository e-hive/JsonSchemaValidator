// Generates src/JsonSchemaValidator/EcmaScriptUnicodeTables.cs from the Unicode Character Database.
// The tables are the Unicode property data that ECMA-262 section 22.2.2.9 names and .NET has no API for:
// the binary properties, Script, Script_Extensions, and the simple case folding of CaseFolding.txt.
// Usage: node tools/generate-regular-expression-tables.js <folder with the UCD 16.0.0 files> <output .cs file>
// The folder must hold PropList.txt, DerivedCoreProperties.txt, DerivedNormalizationProps.txt,
// DerivedBinaryProperties.txt (from extracted/), emoji-data.txt (from emoji/), Scripts.txt, ScriptExtensions.txt,
// PropertyValueAliases.txt and CaseFolding.txt.
// The version is 16.0.0 because .NET 10 reports General_Category from Unicode 16.0.0, and the other tables must agree with it.
"use strict";
const fs = require("fs"), path = require("path");
const folder = process.argv[2], output = process.argv[3];
if (!folder || !output) {
  console.error("Usage: node tools/generate-regular-expression-tables.js <ucd folder> <output .cs file>");
  process.exit(2);
}
const version = "16.0.0";

function read(name) {
  const text = fs.readFileSync(path.join(folder, name), "utf8");
  // emoji-data.txt gives its version as "16.0"; the other files give "16.0.0" in their first lines.
  const header = text.split("\n").slice(0, 12).join("\n");
  if (!header.includes(version.replace(/\.0$/, ""))) {
    throw new Error(`${name} does not say it is version ${version} in its first lines.`);
  }
  return text;
}

// Reads lines of the form "0000..007F ; Name # comment" into a map from name to a list of [first, last].
function readRangeFile(name, nameFilter) {
  const result = new Map();
  for (const raw of read(name).split("\n")) {
    const line = raw.replace(/#.*/, "").trim();
    if (line === "") continue;
    const fields = line.split(";").map(field => field.trim());
    const bounds = fields[0].split("..");
    const first = parseInt(bounds[0], 16), last = parseInt(bounds[bounds.length - 1], 16);
    const value = fields[1];
    if (nameFilter && !nameFilter(value, fields)) continue;
    if (!result.has(value)) result.set(value, []);
    result.get(value).push([first, last]);
  }
  return result;
}

// Sorts and merges ranges that overlap or touch.
function normalize(ranges) {
  const sorted = ranges.slice().sort((a, b) => a[0] - b[0]);
  const merged = [];
  for (const [first, last] of sorted) {
    if (merged.length > 0 && first <= merged[merged.length - 1][1] + 1) {
      merged[merged.length - 1][1] = Math.max(merged[merged.length - 1][1], last);
    } else {
      merged.push([first, last]);
    }
  }
  return merged;
}

function fromMembership(member) {
  const ranges = [];
  let start = -1;
  for (let codePoint = 0; codePoint <= 0x110000; codePoint++) {
    const inside = codePoint <= 0x10FFFF && member[codePoint];
    if (inside && start < 0) start = codePoint;
    if (!inside && start >= 0) { ranges.push([start, codePoint - 1]); start = -1; }
  }
  return ranges;
}

// The binary properties of the ECMA-262 table "Binary Unicode property aliases and their canonical property names",
// with the file each one comes from. ASCII, Any and Assigned are computed by the library and are not in the tables.
const binarySources = {
  "PropList.txt": [
    "ASCII_Hex_Digit", "Bidi_Control", "Dash", "Deprecated", "Diacritic", "Extender", "Hex_Digit",
    "IDS_Binary_Operator", "IDS_Trinary_Operator", "Ideographic", "Join_Control", "Logical_Order_Exception",
    "Noncharacter_Code_Point", "Pattern_Syntax", "Pattern_White_Space", "Quotation_Mark", "Radical",
    "Regional_Indicator", "Sentence_Terminal", "Soft_Dotted", "Terminal_Punctuation", "Unified_Ideograph",
    "Variation_Selector", "White_Space",
  ],
  "DerivedCoreProperties.txt": [
    "Alphabetic", "Case_Ignorable", "Cased", "Changes_When_Casefolded", "Changes_When_Casemapped",
    "Changes_When_Lowercased", "Changes_When_Titlecased", "Changes_When_Uppercased", "Default_Ignorable_Code_Point",
    "Grapheme_Base", "Grapheme_Extend", "ID_Continue", "ID_Start", "Lowercase", "Math", "Uppercase",
    "XID_Continue", "XID_Start",
  ],
  "DerivedNormalizationProps.txt": ["Changes_When_NFKC_Casefolded"],
  "DerivedBinaryProperties.txt": ["Bidi_Mirrored"],
  "emoji-data.txt": [
    "Emoji", "Emoji_Component", "Emoji_Modifier", "Emoji_Modifier_Base", "Emoji_Presentation", "Extended_Pictographic",
  ],
};

const tables = []; // [key, ranges, comment]
for (const [file, names] of Object.entries(binarySources)) {
  const wanted = new Set(names);
  const data = readRangeFile(file, value => wanted.has(value));
  for (const name of names) {
    if (!data.has(name)) throw new Error(`${file} has no property ${name}`);
    tables.push([`Binary:${name}`, normalize(data.get(name)), `${name}, from ${file}.`]);
  }
}

// Script values: the canonical long name and every alias in PropertyValueAliases.txt.
const scriptAliases = [];
const shortToLong = new Map();
for (const raw of read("PropertyValueAliases.txt").split("\n")) {
  const line = raw.replace(/#.*/, "").trim();
  if (!line.startsWith("sc ")) continue;
  const fields = line.split(";").map(field => field.trim());
  const shortName = fields[1], longName = fields[2];
  shortToLong.set(shortName, longName);
  for (const alias of fields.slice(1)) scriptAliases.push([alias, longName]);
}

const scriptOf = new Array(0x110000).fill("Unknown");
const scripts = readRangeFile("Scripts.txt");
for (const [name, ranges] of scripts) {
  if (![...shortToLong.values()].includes(name)) throw new Error(`Scripts.txt names ${name}, which PropertyValueAliases.txt does not list`);
  for (const [first, last] of ranges) for (let codePoint = first; codePoint <= last; codePoint++) scriptOf[codePoint] = name;
}

const extensionsOf = new Array(0x110000).fill(null);
for (const raw of read("ScriptExtensions.txt").split("\n")) {
  const line = raw.replace(/#.*/, "").trim();
  if (line === "") continue;
  const fields = line.split(";").map(field => field.trim());
  const bounds = fields[0].split("..");
  const first = parseInt(bounds[0], 16), last = parseInt(bounds[bounds.length - 1], 16);
  const names = fields[1].split(/\s+/).map(shortName => {
    if (!shortToLong.has(shortName)) throw new Error(`ScriptExtensions.txt names ${shortName}, which PropertyValueAliases.txt does not list`);
    return shortToLong.get(shortName);
  });
  for (let codePoint = first; codePoint <= last; codePoint++) extensionsOf[codePoint] = names;
}

const longNames = [...new Set(shortToLong.values())].sort();
for (const name of longNames) {
  const scriptMember = new Uint8Array(0x110000), extensionMember = new Uint8Array(0x110000);
  for (let codePoint = 0; codePoint <= 0x10FFFF; codePoint++) {
    if (scriptOf[codePoint] === name) scriptMember[codePoint] = 1;
    const extensions = extensionsOf[codePoint] ?? [scriptOf[codePoint]];
    if (extensions.includes(name)) extensionMember[codePoint] = 1;
  }
  tables.push([`Script:${name}`, fromMembership(scriptMember), `Script=${name}, from Scripts.txt.`]);
  tables.push([`Script_Extensions:${name}`, fromMembership(extensionMember), `Script_Extensions=${name}, from ScriptExtensions.txt and Scripts.txt.`]);
}

// Simple case folding: the C and S lines of CaseFolding.txt, as ECMA-262 section 22.2.2.7.3 (Canonicalize) asks with the "u" flag.
const folding = [];
for (const raw of read("CaseFolding.txt").split("\n")) {
  const line = raw.replace(/#.*/, "").trim();
  if (line === "") continue;
  const fields = line.split(";").map(field => field.trim());
  if (fields[1] !== "C" && fields[1] !== "S") continue;
  folding.push([parseInt(fields[0], 16), parseInt(fields[2], 16)]);
}
folding.sort((a, b) => a[0] - b[0]);

function hex(value) { return "0x" + value.toString(16).toUpperCase().padStart(4, "0"); }
function writeInts(lines, values) {
  for (let index = 0; index < values.length; index += 8) {
    lines.push("        " + values.slice(index, index + 8).map(hex).join(", ") + ",");
  }
}

const lines = [];
lines.push("\uFEFF// <auto-generated>");
lines.push(`// Generated by tools\\generate-regular-expression-tables.js from the Unicode Character Database ${version}.`);
lines.push("// Do not edit by hand: change the generator and run it again.");
lines.push("// </auto-generated>");
lines.push("");
lines.push("namespace JsonSchemaValidator;");
lines.push("");
lines.push("/// <summary>");
lines.push(`/// Unicode ${version} property data for ECMA-262 regular expressions (ECMA-262 section 22.2.2.9) that .NET has no API for.`);
lines.push("/// A property table is a flat list of pairs: first code point, last code point, sorted, not overlapping, both ends inclusive.");
lines.push("/// </summary>");
lines.push("internal static class EcmaScriptUnicodeTables");
lines.push("{");
lines.push("    /// <summary>");
lines.push("    /// The key of every property table, in the order of <see cref=\"PropertyTableStarts\"/>.");
lines.push("    /// A key is \"Binary:\", \"Script:\" or \"Script_Extensions:\" followed by the canonical name.");
lines.push("    /// </summary>");
lines.push("    internal static readonly string[] PropertyTableKeys =");
lines.push("    [");
for (const [key] of tables) lines.push(`        "${key}",`);
lines.push("    ];");
lines.push("");
const starts = [];
const data = [];
for (const [, ranges] of tables) {
  starts.push(data.length);
  for (const [first, last] of ranges) data.push(first, last);
}
starts.push(data.length);
lines.push("    /// <summary>");
lines.push("    /// The index in <see cref=\"PropertyTableData\"/> where each table starts, with one more entry for the end of the last table.");
lines.push("    /// </summary>");
lines.push("    internal static ReadOnlySpan<int> PropertyTableStarts =>");
lines.push("    [");
writeInts(lines, starts);
lines.push("    ];");
lines.push("");
lines.push("    /// <summary>");
lines.push(`    /// Every property table, one after the other. ${data.length / 2} ranges.`);
lines.push("    /// </summary>");
lines.push("    internal static ReadOnlySpan<int> PropertyTableData =>");
lines.push("    [");
writeInts(lines, data);
lines.push("    ];");
lines.push("");
lines.push("    /// <summary>");
lines.push("    /// Every Script value name and alias from PropertyValueAliases.txt, each followed by its canonical long name.");
lines.push("    /// </summary>");
lines.push("    internal static readonly string[] ScriptValueAliases =");
lines.push("    [");
for (const [alias, longName] of scriptAliases) lines.push(`        "${alias}", "${longName}",`);
lines.push("    ];");
lines.push("");
lines.push("    /// <summary>");
lines.push(`    /// Simple case folding: the status C and S lines of CaseFolding.txt. Pairs of code point and folded code point, sorted. ${folding.length} pairs.`);
lines.push("    /// </summary>");
lines.push("    internal static ReadOnlySpan<int> SimpleCaseFolding =>");
lines.push("    [");
writeInts(lines, folding.flat());
lines.push("    ];");
lines.push("}");
lines.push("");
fs.writeFileSync(output, lines.join("\r\n"), "utf8");
console.log(`${tables.length} tables, ${data.length / 2} ranges, ${scriptAliases.length} script aliases, ${folding.length} folding pairs.`);
