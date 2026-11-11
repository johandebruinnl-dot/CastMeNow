# Project export browser dependencies

These production browser builds come from pinned npm tarballs. The npm SHA-512 integrity values were checked before copying the scripts byte for byte. Cast Me Now loads the scripts from this folder when exporting.

- **html-to-image 1.11.13** provides `html-to-image.js` from `package/dist/html-to-image.js`. SHA-256 `a90b42909d80964269ef6d5f3d1e4a5a7e2a4c263a5d2a76a9e7151901343262`. [Upstream release](https://github.com/bubkoo/html-to-image/releases/tag/v1.11.13) · [npm tarball](https://registry.npmjs.org/html-to-image/-/html-to-image-1.11.13.tgz)
- **jsPDF 4.2.1** provides `jspdf.umd.min.js` from `package/dist/jspdf.umd.min.js`. SHA-256 `e6551fcdc32f09d6853b2c5126d18d01d9447e0da618a41a11ebeee0f6c20d54`. [Upstream release](https://github.com/parallax/jsPDF/releases/tag/v4.2.1) · [npm tarball](https://registry.npmjs.org/jspdf/-/jspdf-4.2.1.tgz)
- **PptxGenJS 4.0.1** provides `pptxgen.bundle.js` from `package/dist/pptxgen.bundle.js`. SHA-256 `4fb9eac5cfefb213e2d8743c2b7151025f31bfb3f834c73c12062916daa0f3f8`. [Upstream release](https://github.com/gitbrent/PptxGenJS/releases/tag/v4.0.1) · [npm tarball](https://registry.npmjs.org/pptxgenjs/-/pptxgenjs-4.0.1.tgz)
- **Mediabunny 1.65.2** provides `mediabunny.mjs` from `package/dist/bundles/mediabunny.min.mjs`. SHA-256 `08149edcc8cf980da65d94a0a54a8fc0fa85a65f89b66f55c906f33618363919`. Mediabunny is available under the Mozilla Public License 2.0. Its corresponding source is in the npm tarball and in the upstream repository. [Source](https://github.com/Vanilagy/mediabunny/tree/173f6b70765fa3a6ffc1c82737514416fa559ef5) · [npm tarball](https://registry.npmjs.org/mediabunny/-/mediabunny-1.65.2.tgz)

The upstream MIT licenses and accompanying bundled dependency notices are in this directory. The PowerPoint bundle includes JSZip 3.10.1 under the MIT option of its dual license. [JSZip license](https://github.com/Stuk/jszip/blob/v3.10.1/LICENSE.markdown)
