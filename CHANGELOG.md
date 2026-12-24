# Changelog
All notable changes to this project will be documented in this file. See [conventional commits](https://www.conventionalcommits.org/) for commit guidelines.

- - -
## [v0.16.0](https://github.com/Occtoo/dotnet-sdk/compare/f168bf1b88cafe152386d405238b9c35ba67a122..v0.16.0) - 2026-12-24
#### Features
- (**sources**) list and filter the entries of a source (#37) - ([f168bf1](https://github.com/Occtoo/dotnet-sdk/commit/f168bf1b88cafe152386d405238b9c35ba67a122)) - Ihor Korotenko

- - -

## [v0.15.1](https://github.com/Occtoo/dotnet-sdk/compare/67414d2135bda26cc998e97ab64a394e054dfa81..v0.15.1) - 2026-12-24
#### Bug Fixes
- (**http**) refuse ids that are a dot segment in request paths (#36) - ([67414d2](https://github.com/Occtoo/dotnet-sdk/commit/67414d2135bda26cc998e97ab64a394e054dfa81)) - Ihor Korotenko

- - -

## [v0.15.0](https://github.com/Occtoo/dotnet-sdk/compare/d7f42144024463d856490324ccf9ed6a2f99ceec..v0.15.0) - 2026-12-24
#### Features
- (**selections**) manage selections, read their entries and type their events (#35) - ([d7f4214](https://github.com/Occtoo/dotnet-sdk/commit/d7f42144024463d856490324ccf9ed6a2f99ceec)) - Ihor Korotenko

- - -

## [v0.14.1](https://github.com/Occtoo/dotnet-sdk/compare/7ea7fd9ec8de1660bcc1939e2008f5e229255140..v0.14.1) - 2026-12-22
#### Bug Fixes
- (**languages**) accept underscore language codes such as en_GB (#34) - ([7ea7fd9](https://github.com/Occtoo/dotnet-sdk/commit/7ea7fd9ec8de1660bcc1939e2008f5e229255140)) - Ihor Korotenko

- - -

## [v0.14.0](https://github.com/Occtoo/dotnet-sdk/compare/51eb643c828eaab7f6010a277ede8a7ed50bd02e..v0.14.0) - 2026-12-18
#### Features
- ![BREAKING](https://img.shields.io/badge/BREAKING-red) (**image-conversions**) add enlarge, trim, minimum size, metadata and color profile settings (#33) - ([51eb643](https://github.com/Occtoo/dotnet-sdk/commit/51eb643c828eaab7f6010a277ede8a7ed50bd02e)) - Patryk Kuszmar

- - -

## [v0.13.1](https://github.com/Occtoo/dotnet-sdk/compare/920aea0d0832cc45be72837e534333b2546ccb9d..v0.13.1) - 2026-12-03
#### Bug Fixes
- (**uploads**) send bytes to R2 as a plain presigned PUT (#31) - ([920aea0](https://github.com/Occtoo/dotnet-sdk/commit/920aea0d0832cc45be72837e534333b2546ccb9d)) - Ihor Korotenko

- - -

## [v0.13.0](https://github.com/Occtoo/dotnet-sdk/compare/609c49c94450415246ec4f916b6f16aca46abe6f..v0.13.0) - 2026-12-01
#### Features
- ![BREAKING](https://img.shields.io/badge/BREAKING-red) (**image-conversions**) convert queues a job and GetJob reads its result (#19) - ([609c49c](https://github.com/Occtoo/dotnet-sdk/commit/609c49c94450415246ec4f916b6f16aca46abe6f)) - Patryk Kuszmar

- - -

## [v0.10.0](https://github.com/Occtoo/dotnet-sdk/compare/748ad6c9abfa428c024204bebc0aa05c35de9608..v0.10.0) - 2026-11-17
#### Features
- (**image-conversions**) manage conversion presets and convert with one (#16) - ([748ad6c](https://github.com/Occtoo/dotnet-sdk/commit/748ad6c9abfa428c024204bebc0aa05c35de9608)) - Patryk Kuszmar

- - -

## [v0.9.0](https://github.com/Occtoo/dotnet-sdk/compare/aef8b56ac78901df3606ccc293473beba0975f39..v0.9.0) - 2026-11-13
#### Features
- (**sources**) list and read a source's folders (#15) - ([aef8b56](https://github.com/Occtoo/dotnet-sdk/commit/aef8b56ac78901df3606ccc293473beba0975f39)) - Patryk Kuszmar

- - -

## [v0.8.0](https://github.com/Occtoo/dotnet-sdk/compare/3d4b328a6e623a678af76c359d8adcebc3756116..v0.8.0) - 2026-11-12
#### Features
- (**image-conversions**) upload an image once and convert it on demand (#14) - ([3d4b328](https://github.com/Occtoo/dotnet-sdk/commit/3d4b328a6e623a678af76c359d8adcebc3756116)) - Patryk Kuszmar

- - -

## [v0.7.0](https://github.com/Occtoo/dotnet-sdk/compare/5acb1402df70209e4296facb6458fea3adb75f90..v0.7.0) - 2026-11-05
#### Features
- (**events**) add endpoint safe-name filters (#12) - ([8f5bcac](https://github.com/Occtoo/dotnet-sdk/commit/8f5bcacf5263efc30ffb03310d624acd48e57897)) - Ihor Korotenko
- (**events**) support managed tag list and value events (#13) - ([5acb140](https://github.com/Occtoo/dotnet-sdk/commit/5acb1402df70209e4296facb6458fea3adb75f90)) - Ihor Korotenko

- - -

## [v0.6.0](https://github.com/Occtoo/dotnet-sdk/compare/8c858418bc9436cf6c09524c184128c555bc9ff1..v0.6.0) - 2026-10-26
#### Features
- ![BREAKING](https://img.shields.io/badge/BREAKING-red) (**assets**) set typed properties on assets and add or replace their files (#10) - ([8c85841](https://github.com/Occtoo/dotnet-sdk/commit/8c858418bc9436cf6c09524c184128c555bc9ff1)) - Patryk Kuszmar
- (**managed-tags**) filter value lists by created and updated time (#11) - ([05ae0fd](https://github.com/Occtoo/dotnet-sdk/commit/05ae0fd8dd4d5159fa81e8fe80011585c0f2530e)) - Joel Jansson

- - -

## [v0.5.0](https://github.com/Occtoo/dotnet-sdk/compare/a4a013ad23fa55077e9d25884472908607a908bf..v0.5.0) - 2026-10-08
#### Features
- (**sources**) delete entries through typed ingest (#9) - ([a4a013a](https://github.com/Occtoo/dotnet-sdk/commit/a4a013ad23fa55077e9d25884472908607a908bf)) - Ihor Korotenko

- - -

## [v0.4.0](https://github.com/Occtoo/dotnet-sdk/compare/7218ad1a6db47fec2b888addebec4053fba666b6..v0.4.0) - 2026-10-05
#### Features
- (**assets**) upload files into a Media data source (#7) - ([c6dcb4f](https://github.com/Occtoo/dotnet-sdk/commit/c6dcb4f28955dbfaea4334352545c21412a80111)) - Patryk Kuszmar
- (**events**) durable-consumer batch pull and acknowledge (#8) - ([7002b3f](https://github.com/Occtoo/dotnet-sdk/commit/7002b3f657d37c43041f3112b9392886bde259f9)) - Joel Jansson
#### Continuous Integration
- (**release**) send the changelog to Linear as the release notes (#6) - ([7218ad1](https://github.com/Occtoo/dotnet-sdk/commit/7218ad1a6db47fec2b888addebec4053fba666b6)) - Ihor Korotenko

- - -

## [v0.3.0](https://github.com/Occtoo/dotnet-sdk/compare/b76fde3d9e5ec7bdb6ea3553244e0fe12c91ae8d..v0.3.0) - 2026-09-24
#### Features
- ![BREAKING](https://img.shields.io/badge/BREAKING-red) (**applications**) application and source management surfaces (#1) - ([f023d48](https://github.com/Occtoo/dotnet-sdk/commit/f023d4874cc8b953f89139601a0fed06e2a445ac)) - Ihor Korotenko
- ![BREAKING](https://img.shields.io/badge/BREAKING-red) (**managed-tags**) managed tags and values (#3) - ([3b1b4c8](https://github.com/Occtoo/dotnet-sdk/commit/3b1b4c8170063c0a357cd0f657053a0eb5730ac7)) - Ihor Korotenko
- (**sources**) typed reads of stored entries (#2) - ([f066451](https://github.com/Occtoo/dotnet-sdk/commit/f0664517251956f7d91fc83400f2c7adb33b7350)) - Ihor Korotenko
#### Documentation
- issue forms, contact routing, and a security policy - ([be01357](https://github.com/Occtoo/dotnet-sdk/commit/be0135773fa1d553c827a19867c48c171eb69251)) - Ihor Korotenko
- use GitHub's own CI badge while the repository is private - ([b76fde3](https://github.com/Occtoo/dotnet-sdk/commit/b76fde3d9e5ec7bdb6ea3553244e0fe12c91ae8d)) - Ihor Korotenko
#### Refactoring
- (**sources**) ingest goes through OcctooTransport.Send<T> (#5) - ([7b2031e](https://github.com/Occtoo/dotnet-sdk/commit/7b2031ef05b20eaaa6e1856e6b679284f259ab99)) - Ihor Korotenko
#### Miscellaneous Chores
- add CODEOWNERS so reviewers are requested automatically - ([467bbb5](https://github.com/Occtoo/dotnet-sdk/commit/467bbb5440c6448477d21ae0b565c4a062fd1194)) - Ihor Korotenko

- - -

## [v0.2.0](https://github.com/Occtoo/dotnet-sdk/compare/8b875470d1df94e72fe8769cb6c1b3e2c3ebbf73..v0.2.0) - 2026-08-24
#### Features
- (**events**) typed parsing and signature verification for event destinations - ([01f4f24](https://github.com/Occtoo/dotnet-sdk/commit/01f4f2411115f1f8691eeb8de4c4f275cf4a8db6)) - Ihor Korotenko
- (**events**) expose the stream metadata endpoint - ([2c4defb](https://github.com/Occtoo/dotnet-sdk/commit/2c4defbb70bf53542d5763f7c2383627af837ea1)) - Ihor Korotenko
- (**events**) typed event consumption — pull, auto-pagination, and SSE streaming - ([d762741](https://github.com/Occtoo/dotnet-sdk/commit/d762741cbfac38626ef8e3a9efd7519c46040eca)) - Ihor Korotenko
- (**examples**) one project per capability, including a live SSE consumer - ([49f16be](https://github.com/Occtoo/dotnet-sdk/commit/49f16beaac18cc34c1ae8b9ecebb828c0c9c4d4d)) - Ihor Korotenko
#### Bug Fixes
- (**sources**) follow the ingest endpoint move to /v1/sources/{sourceId} - ([0b7bf27](https://github.com/Occtoo/dotnet-sdk/commit/0b7bf27f9b18b4c3a0e6fbc34abf9d35fdc86666)) - Ihor Korotenko
- package icon and nuget.org-compatible README badges - ([8b87547](https://github.com/Occtoo/dotnet-sdk/commit/8b875470d1df94e72fe8769cb6c1b3e2c3ebbf73)) - Ihor Korotenko
#### Documentation
- explain how the secret-scanning hook degrades without local setup - ([ea3d5a1](https://github.com/Occtoo/dotnet-sdk/commit/ea3d5a127bfaddfe08e32cb2af82c2a711deea7c)) - Ihor Korotenko
#### Continuous Integration
- block leaked secrets with gitleaks locally and in CI - ([aa53cc7](https://github.com/Occtoo/dotnet-sdk/commit/aa53cc77d80fef8757e89bae2445d9a101ab2d1a)) - Ihor Korotenko

- - -

Changelog generated by [cocogitto](https://github.com/cocogitto/cocogitto).