# Bundled 3DMigoto host — notices

Four binaries here are shipped byte-identical from their makers' releases; the configuration and
the in-game key list are Epiphyllum Mod Loader's own. Nothing is linked into the Epiphyllum Mod Loader application (MIT, repo root).

| File | Source | License |
|---|---|---|
| `3DMigoto Loader.exe` | `3Dmigoto-1.3.16.zip` (`loader\x64\`), <https://github.com/bo3b/3Dmigoto> release 1.3.16 | GPL-3 (bo3b, DarkStarSword et al.) |
| `d3d11.dll` | `XXMI-PACKAGE-v1.4.5.zip`, <https://github.com/SpectrumQT/XXMI-Libs-Package> release v1.4.5 (a maintained 3Dmigoto build; source <https://github.com/SpectrumQT/3Dmigoto>) | GPL-3 |
| `d3dcompiler_47.dll` | Same XXMI package. Microsoft "Direct3D HLSL Compiler for Redistribution" 10.0.22621.3233, Authenticode-signed | Microsoft redistributable terms — **not** GPL |
| `vcomp140.dll` | Microsoft C/C++ OpenMP Runtime 14.51.36247.0, a file of the Microsoft Visual C++ Redistributable (x64), Authenticode-signed. `d3d11.dll` imports it | Microsoft redistributable terms — **not** GPL |
| `d3dx.ini` | Written for Epiphyllum Mod Loader, using 3DMigoto's documented keys | GPL-3 |
| `help.hlsl`, `help.dds` | The key list F1 shows in game: a shader written for Epiphyllum Mod Loader, and the image it draws, whose text is set in Inter (SIL Open Font License 1.1) | GPL-3 |
| `LICENSE.GPL.txt` | The GNU GPL v3 text, for the components above | — |

SHA-256 of the shipped files, and of the release zips they were taken from:

```
f53f13e2aa476c1afcadf1fb47d35f2e9ee6b805ff57c78a2dd5468de7b036ca  3DMigoto Loader.exe
7d8b4bcba846a1883758a085c5e1190dcc1f6235bdb9d557b03adfcd703f9764  d3d11.dll
86110ac1986ff0e4f35e1a797a3ede99233c4a5bd12edacc6dd45750e22b4171  d3dcompiler_47.dll
95d4ce4a6802d1e18b5e0e1722cc30ea72ca7e033f83828f05c0b7b993fe7cbf  vcomp140.dll
1e097eaed99270f2444e3a70eff68194b751f6be19d0edadc40a780074152558  3Dmigoto-1.3.16.zip
6e57b6e71ad41f7761bc2634ec6b8068f1254c00dedd4cca79c1cd57c6fdafea  XXMI-PACKAGE-v1.4.5.zip (GitHub-published digest)
```

These are the files as released. **Settings → 3DMigoto build → Update** in the app replaces
`d3d11.dll`, and the DLLs it needs, with those of a release the user chooses, and writes `host_update.json`
in the same folder, naming the repository, release and package they came from.

Beware: `3dmigoto.com` is a phishing site unaffiliated with the real 3Dmigoto project.
