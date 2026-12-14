# Third-party Components (Windows application)

Licence expressions were read from nuget.org registration metadata on 2026-12-15.

| Package | Version | Licence | Use |
|---|---|---|---|
| CommunityToolkit.Mvvm | 8.4.2 | MIT | MVVM source generators |
| QRCoder | 1.9.0 | MIT | Pairing QR code |
| Microsoft.Data.Sqlite (+ SQLitePCLRaw bundle; SQLite itself is public domain) | 10.0.16 | MIT | Database |
| System.Security.Cryptography.ProtectedData | 10.0.0 | MIT | DPAPI |
| PDFsharp-MigraDoc | **[6.2.4] pinned** | MIT (6.5.0+ is AGPL-3.0-only, see ADR-0004) | PDF reports |
| System.Security.Cryptography.Pkcs | 10.0.16 (direct override) | MIT | Replaces the vulnerable transitive 8.0.1 from PDFsharp 6.2.4 (GHSA-846f-f764-76mx high, GHSA-2fmv-rv2c-59x7 moderate) |
| Microsoft.AspNetCore.App (shared framework) | 10.0 | MIT | Kestrel / WebSockets |
| xunit.v3 / xunit.runner.visualstudio | 4.0.4 / 4.0.2 | Apache-2.0 | tests only |
| Microsoft.NET.Test.Sdk | 18.13.0 | MIT | tests only |

The .NET runtime is bundled in the self-contained build (MIT). Before release:

- generate a full SBOM (`dotnet list package --include-transitive`, CycloneDX);
- include the licence texts in the installer.
