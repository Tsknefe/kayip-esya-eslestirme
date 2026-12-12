# Vision model selection — 2026-12-12

Base: `d487d2c21dc780790eb964c768358d100bc04347`. Retain Gemma 3 4B with the exact measured D system prompt. Shared 39-label vocabulary, advisory-only behavior, existing local-only inference and privacy gates remain unchanged. Qwen is experimental only; no production endpoint/model configuration changes.

| Evaluation | Exact clear | Wrong clear | Safe abstention (ambiguous) | Wrong specific (ambiguous) |
|---|---:|---:|---:|---:|
| Gemma D, previous 7 clear + 1 ambiguous | 7/7 | 0 | 1/1 | 0 |
| Gemma D, new 4 clear + 2 ambiguous | 3/4 | 1 | 0/2 | 2 |
| Gemma D, combined | 10/11 | 1 | 1/3 | 2 |
| Qwen D, same combined images | 9/11 | 2 | 2/3 | 1 |
| Gemma D + E verifier, combined | 3/11 | 0 | 2/3 | 1 |

The E gate rejected eight clear objects, including an invalid verifier response; the empty-table false positive survived. Reject the E gate. D improves thermos recognition on this pilot but still mistakes one water bottle for a thermos, gives a specific label to an ambiguous container and identifies the purported empty table as a notebook. Qwen also misclassifies two bottles; it abstains on the purported empty table. Image labels were supplied by the operator and were not independently audited. Color and brand accuracy were not established. Descriptive latency is not a controlled benchmark.

This is a pragmatic demo candidate, not proof of general accuracy, independent validation, or legal processing approval. The final eight-image holdout was not performed; do not report it as a pass. Keep normal demo processing restrictions unchanged. Use only non-personal synthetic demonstration data for the separate technical demo. All suggestions require human review; no automated record updates. Preserve the known failure cases. No model download or change to APK, EXE or databases is part of this source change.

## Local evidence (do not commit raw images, accounts or database files)

- `Vision-Ayrim-BD-20261212-143210-856856.json` SHA256 `c153ab7a96a73737309fa86a66e3276cabed032a566016e37278f1e7a611a1d9`
- `Vision-Verifier-E-20261212-144107-358287.json` SHA256 `6ee8e26eec3c70908c359018d70ae5b33a282317226c9b454517ed341865906a`
- `Vision-Qwen-Gemma-20261212-185639-038396.json` SHA256 `4985e5d3db1a23cacaed41a88091cebeb47143e6be68f10c5a84b3707970557e`
- Gemma digest `68ceab7e468a31c988b44d5a4984a0e21f58c4f7158c6ce29c1804babac38df7`; Qwen digest `84f7ed8042fa7cdbd902f7dcb7d0370e032095047cc3244179f263b77b5bc318`
- D prompt SHA256 `e955e003f855398e0dab7f80225d0aa912800daea5b84ca6ff66655659cccd64`; JSON mode, temperature 0, num_predict 180.

A fake HTTP handler regression test verifies the exact transmitted D prompt hash, user prompt, options, advisory null behavior and configured model. This does not measure real model accuracy. Backend tests and packaged runtime verification remain required before delivery.
