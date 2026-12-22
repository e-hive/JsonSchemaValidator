# Unicode tables

`src/JsonSchemaValidator/Formats/UnicodeDataTables.cs` holds code point tables that the `idn-hostname` and `idn-email` checks use. Two tools here made it and check it.

- `TableGenerator` reads the Unicode 16.0.0 data files and writes `UnicodeDataTables.cs`. It computes the IDNA2008 derived property with the rules of RFC 5892 section 3. It also writes the tables for Virama, Joining_Type, five scripts and Bidi_Class (RFC 5892 appendix A and RFC 5893), and the code points that UTS 46 marks "ignored".
- `TableChecker` builds the checkers in `src/JsonSchemaValidator/Formats` and asks them about every code point from U+0000 to U+10FFFF. It prints how many answers differ from the data files, and for the derived property, also from the IANA table for Unicode 12.0.0. The last line gives the total. It should be 0. The lines about the UTS 46 mapping are for information and do not count in the total.
- `Shared` has the code both tools use to read the files.

Neither tool is in `JsonSchemaValidator.slnx`, and neither is part of the library or the test build.

## Files to download

The data files are not in the repository. Put them in one folder, with the same names, in this layout.

From `https://www.unicode.org/Public/16.0.0/ucd/`:

- `UnicodeData.txt`
- `PropList.txt`
- `DerivedCoreProperties.txt`
- `DerivedNormalizationProps.txt`
- `Blocks.txt`
- `HangulSyllableType.txt`
- `Scripts.txt`
- `extracted/DerivedBidiClass.txt`
- `extracted/DerivedCombiningClass.txt`
- `extracted/DerivedJoiningType.txt`

From `https://www.unicode.org/Public/idna/16.0.0/`:

- `IdnaMappingTable.txt`

For `TableChecker` only, from IANA, saved under a new name:

- `https://www.iana.org/assignments/idna-tables-12.0.0/idna-tables-properties.csv`, saved as `idna-tables-properties-12.0.0.csv`

The data files are under the Unicode License V3, in `src/JsonSchemaValidator/Formats/UNICODE-LICENSE.txt`.

## Commands

Run these in pwsh from the root of the repository. Set `$unicodeFolder` to the folder that holds the files.

```powershell
$unicodeFolder = 'C:\unicode\16.0.0'
```

Download the files:

```powershell
$ucd = 'https://www.unicode.org/Public/16.0.0/ucd'
New-Item -ItemType Directory -Force (Join-Path $unicodeFolder 'extracted') | Out-Null
foreach ($name in 'UnicodeData.txt', 'PropList.txt', 'DerivedCoreProperties.txt', 'DerivedNormalizationProps.txt', 'Blocks.txt', 'HangulSyllableType.txt', 'Scripts.txt', 'extracted/DerivedBidiClass.txt', 'extracted/DerivedCombiningClass.txt', 'extracted/DerivedJoiningType.txt') {
    Invoke-WebRequest "$ucd/$name" -OutFile (Join-Path $unicodeFolder $name)
}
Invoke-WebRequest 'https://www.unicode.org/Public/idna/16.0.0/IdnaMappingTable.txt' -OutFile (Join-Path $unicodeFolder 'IdnaMappingTable.txt')
Invoke-WebRequest 'https://www.iana.org/assignments/idna-tables-12.0.0/idna-tables-properties.csv' -OutFile (Join-Path $unicodeFolder 'idna-tables-properties-12.0.0.csv')
```

Regenerate the tables:

```powershell
dotnet run --project tools\unicode-tables\TableGenerator -- $unicodeFolder src\JsonSchemaValidator\Formats\UnicodeDataTables.cs
```

Check them:

```powershell
dotnet run --project tools\unicode-tables\TableChecker -- $unicodeFolder
```

With the 16.0.0 files, the generator writes the file that is in the repository, byte for byte, and the checker ends with `TOTAL differing code points over the checked tables: 0`.
