# Verifying package signatures

Check that a Canton .NET SDK package you downloaded is the one nuget.org accepted from the `peaceful` account, against a certificate fingerprint you pin yourself.

Back to the [README](../../README.md).

## What is signed

nuget.org signs every package it accepts with its repository certificate. The signature covers the package contents and records the service index URL and the nuget.org account names that owned the package at upload. Every Canton .NET SDK package is published from the nuget.org account `peaceful`, so a package you trust carries `Owners: peaceful`.

The signer is nuget.org, not Peaceful Studio OÜ. The signature proves that nuget.org accepted the upload from the `peaceful` account and that the bytes have not changed since. It does not name the build that produced them.

You can confirm the owner name on the [`peaceful` profile](https://www.nuget.org/profiles/peaceful), which every package page links to under its owners.

## Verify a package

A plain `dotnet nuget verify` only proves that some valid signature covers the file. A package owned by anyone else passes it too, so the signature lines it prints are not a check on their own. The check is a `nuget.config` that names the certificate fingerprint and the owner you expect, so that `dotnet nuget verify` fails for any package signed by another certificate or owned by another account.

Write the pin into a `nuget.config` in an empty directory, together with the packages you verify:

```xml
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <trustedSigners>
    <repository name="nuget.org" serviceIndex="https://api.nuget.org/v3/index.json">
      <certificate fingerprint="1F4B311D9ACC115C8DC8018B5A49E00FCE6DA8E2855F9F014CA6F34570BC482D" hashAlgorithm="SHA256" allowUntrustedRoot="false" />
      <owners>peaceful</owners>
    </repository>
  </trustedSigners>
</configuration>
```

Compare the fingerprint with the [nuget.org certificate](#the-nugetorg-certificate) below and with the index nuget.org serves, rather than trusting the copy on this page alone. Then download a package and verify it against that file. The commands use `Daml.Runtime` at `0.8.3`; substitute any package id and version.

```bash
curl -sSfLO https://api.nuget.org/v3-flatcontainer/daml.runtime/0.8.3/daml.runtime.0.8.3.nupkg
dotnet nuget verify --all -v detailed --configfile nuget.config daml.runtime.0.8.3.nupkg
```

The package id and version in the URL are lowercase. The command exits `0` only when the package carries a signature made with the pinned certificate and `peaceful` is among its owners. This is the output of that run, trimmed to the lines that matter:

```text
Verifying Daml.Runtime.0.8.3
Content hash: Z17WRD0pnFAjrkgqEw0/pjBXdoF/wON87oW3wLJ7wD7iQYA61Id917O1IldjT8eAlAFgvtxDNCg+XUzuTZc0bQ==
daml.runtime.0.8.3.nupkg
Signature Hash Algorithm: SHA256

Signature type: Repository
Service index: https://api.nuget.org/v3/index.json
Owners: peaceful
Verifying the repository primary signature with certificate:
  Subject Name: CN=NuGet.org Repository by Microsoft, O=NuGet.org Repository by Microsoft, L=Redmond, S=Washington, C=US
  SHA1 hash: C72FE7739A9EECB8EC1E4F596DB3BB74039B1DE2
  SHA256 hash: 1F4B311D9ACC115C8DC8018B5A49E00FCE6DA8E2855F9F014CA6F34570BC482D
  Issued by: CN=DigiCert Trusted G4 Code Signing RSA4096 SHA384 2021 CA1, O="DigiCert, Inc.", C=US
  Valid from: 2/23/2024 12:00:00 AM to 5/18/2027 11:59:59 PM
Timestamp: 12/11/2026 2:46:32 PM
Verifying repository primary signature's timestamp with timestamping service certificate:
  Subject Name: CN=DigiCert SHA256 RSA4096 Timestamp Responder 2026 1, O="DigiCert, Inc.", C=US
  SHA1 hash: 51D9ABDA034973D84F4266ACA48248E6B369C439
  SHA256 hash: 2DA09DA7F4131F9FE72DB6C5E6E9C9656755AF043F1EA742CC0D2120E141EBFC
  Issued by: CN=DigiCert Trusted G4 TimeStamping RSA4096 SHA256 2025 CA1, O="DigiCert, Inc.", C=US
  Valid from: 8/5/2026 12:00:00 AM to 11/4/2037 11:59:59 PM

Successfully verified package 'Daml.Runtime.0.8.3'.
```

`dotnet nuget verify` prints dates in your machine's local time zone. The sample was captured with `TZ=UTC`, so its times read as the UTC times in the certificate table below.

With the same `nuget.config`, `dotnet nuget verify --all` passed each of the 17 `Canton.Ledger.*` and `Daml.*` packages published at `0.8.3`.

Keep `--configfile nuget.config` on every command. Without it, `dotnet nuget verify` also reads the `nuget.config` files above the working directory and your user-level one. In a folder that holds the pin, a user-level `<repository>` entry never widened it, but a user-level `<author>` entry for another signer's certificate did, and a package signed by that author then passed. In a folder without the pin, the user-level config alone decides: with a user-level entry that trusted only the owner `Microsoft`, the run without the flag failed `Daml.Runtime` and passed `Microsoft.Extensions.Logging.Abstractions`. With `--configfile` only the file you name is read, and a path that does not exist is an error, so a missing pin cannot pass silently.

### A package signed by anyone else fails

Two packages that nuget.org signed for other owners, run through the same `nuget.config`, both exit `1` with `NU3034`:

- `Microsoft.Extensions.Logging.Abstractions` `10.0.0` carries nuget.org's current repository certificate, the pinned fingerprint, but its owners are `aspnet, dotnetframework, Microsoft`. The owner pin rejects it.
- `Newtonsoft.Json` `13.0.3` is signed by its own publisher, and its repository signature uses an earlier nuget.org certificate (`5A2901D6ADA3D18260B9C6DFE2133C95D74B9EEF6AE0E5DC334C8454D1477DF4`) and the owners `dotnetfoundation, jamesnk, newtonsoft`. The fingerprint pin and the owner pin both reject it.

```text
Finished with 1 errors and 0 warnings.
error: NU3034: This package is signed but not by a trusted signer.

Package signature validation failed.
```

### Do not pin from the downloaded file

`dotnet nuget trust repository nuget.org <package>.nupkg --owners peaceful --configfile nuget.config` is a shortcut for the entry above, but it copies the certificate out of the file you give it. It makes no comparison: run on the `Newtonsoft.Json` package it reported `Successfully added a trusted repository 'nuget.org'` and wrote `5A2901D6…7DF4` into the config as the trusted fingerprint. Used on a file you have not already checked, it pins whatever signed that file. Write the entry by hand from the fingerprint above.

### Use the pin with `verify`, not for restore

The pinned `nuget.config` is for the explicit `dotnet nuget verify` command. Do not put it in the config your project restores with. When restore verifies signatures, an entry that trusts only `peaceful` applies to every package from nuget.org, including your dependencies, and each of them must satisfy it. With `DOTNET_NUGET_SIGNATURE_VERIFICATION` set to `true`, restoring `Canton.Ledger.Kernel` `0.8.3` against this config restored nothing and failed `NU3034` on its dependencies, such as `Grpc.Net.Client`, `Google.Protobuf` and `Microsoft.Extensions.Configuration`, because their owners are not `peaceful`. It failed the same with and without `signatureValidationMode` set to `require`.

Whether restore verifies signatures at all depends on the operating system, as Microsoft documents in its page on NuGet signed package verification:

- **Windows:** verification is always enabled during package restore.
- **Linux:** verification is enabled by default since the .NET 8 SDK. Set the environment variable `DOTNET_NUGET_SIGNATURE_VERIFICATION` to `false` to opt out.
- **macOS:** verification is disabled by default during package restore. Set `DOTNET_NUGET_SIGNATURE_VERIFICATION` to `true` to opt in. Microsoft recommends that you do not enable it.

On macOS, and on Linux if you opted out, restore checks no signature, so the explicit `dotnet nuget verify` above is the check.

If you want restore to check signatures as well, give it a config of its own that trusts nuget.org's certificates without an owner list. Restoring `Canton.Ledger.Kernel` `0.8.3` with verification on and this config succeeded:

```xml
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <config>
    <add key="signatureValidationMode" value="require" />
  </config>
  <trustedSigners>
    <repository name="nuget.org" serviceIndex="https://api.nuget.org/v3/index.json">
      <certificate fingerprint="0E5F38F57DC1BCC806D8494F4F90FBCEDD988B46760709CBEEC6F4219AA6157D" hashAlgorithm="SHA256" allowUntrustedRoot="false" />
      <certificate fingerprint="5A2901D6ADA3D18260B9C6DFE2133C95D74B9EEF6AE0E5DC334C8454D1477DF4" hashAlgorithm="SHA256" allowUntrustedRoot="false" />
      <certificate fingerprint="1F4B311D9ACC115C8DC8018B5A49E00FCE6DA8E2855F9F014CA6F34570BC482D" hashAlgorithm="SHA256" allowUntrustedRoot="false" />
    </repository>
  </trustedSigners>
</configuration>
```

This accepts any package nuget.org signed, so it does not check who owns it; the owner pin stays with `dotnet nuget verify`. List all three certificates: a config naming only the current one failed `NU3034` on `Microsoft.Extensions.Logging.Abstractions` `8.0.1`, which nuget.org signed with the 2021 to 2024 certificate.

## The nuget.org certificate

| | |
|---|---|
| Subject | `CN=NuGet.org Repository by Microsoft` |
| SHA-256 fingerprint | `1F4B311D9ACC115C8DC8018B5A49E00FCE6DA8E2855F9F014CA6F34570BC482D` |
| Valid from | 2024-02-23 00:00:00 UTC |
| Valid until | 2027-05-18 23:59:59 UTC |

These values were read from nuget.org's repository signatures index on 2026-12-12 and match the certificate on the package above. The index is the source of truth, and the fingerprint and expiry here stop being current when nuget.org rotates:

```bash
curl -sS https://api.nuget.org/v3-index/repository-signatures/5.0.0/index.json
```

It lists every repository certificate nuget.org has used, with `notBefore`, `notAfter` and the SHA-256 fingerprint in lowercase. On the capture date it listed three: 2018 to 2021, 2021 to 2024 and the current one above.

### When nuget.org rotates the certificate

nuget.org signs new uploads with the new certificate after a rotation. A config that pins only the old fingerprint then fails with `NU3034` on packages published after the rotation. `trust sync` refreshes the certificates of a `nuget.org` entry that already exists in the config, from the index:

```bash
dotnet nuget trust sync nuget.org --configfile nuget.config
```

`trust sync` does not create the entry: on a config without one it exits `1` with `A trusted repository 'nuget.org' does not exist.` Without `--configfile` it updates whichever `nuget.config` holds the entry, searching from the current folder upwards through your user-level config, so it can edit a file other than the one you pinned. It rewrites the certificates of the entry from the index and keeps your `<owners>` list. Run it before the current certificate expires on 2027-05-18, and again whenever the index lists a certificate your config lacks. This run started from a config pinning only the 2021 to 2024 certificate (and failing `NU3034` against the `0.8.3` package), then synced:

```text
$ dotnet nuget trust sync nuget.org --configfile nuget.config
Successfully synchronized the trusted repository 'nuget.org'.
```

The entry afterwards listed all three fingerprints, still with `<owners>peaceful</owners>`, and `dotnet nuget verify --all` on the package exited `0`.

## NU3034

```text
error: NU3034: This package is signed but not by a trusted signer.

Package signature validation failed.
```

`NU3034` means the package's signature does not match any `trustedSigners` entry you configured. Two causes cover what this page sets up:

- **The owner does not match.** The `<owners>` list does not contain an owner of the package. A package owned by anyone other than `peaceful` fails against `<owners>peaceful</owners>`. Check the `Owners:` line in the verbose output against the owner you meant to pin. Running the pinned config against `Microsoft.Extensions.Logging.Abstractions` `10.0.0` produced the error above.
- **The fingerprint is not pinned.** nuget.org signed the package with a certificate your entry does not list, typically after a rotation. Run `dotnet nuget trust sync nuget.org --configfile nuget.config`.
