# Vision category pilot — 2026-12-12

Base commit: `e416df8`. Model: `gemma3:4b` (`68ceab7e468a31c988b44d5a4984a0e21f58c4f7158c6ce29c1804babac38df7`).

Exploratory pilot: 7 clear images and 1 ambiguous image, separate from the original development thermos image. A: 4/7 exact, 3 incorrect. B: 6/7 exact, 1 incorrect (thermos classified as water bottle). C: 0/7 exact, 7 invalid categories. Ambiguous: A umbrella, B/C Other; none returned explicit null. Original development photo: A bag, B bottle, C invalid. No accuracy claim beyond this small pilot; no color or brand ground truth, no statistical generalization. Timings are not controlled for warm-up.

Candidate: exact measured B prompt, shared category vocabulary (39 labels), curated exact aliases, Other treated as unverified, common parent category mapping, calculator vocabulary. Termos and Matara remain distinct. All suggestions remain advisory; no authorization, persistence, or model access gates are changed. The normalized output policy is new and requires regression and real-model verification. No production release approval is implied.

Evidence (local only): `D:/MobileDev/Resume-State/Vision-Category-Pilot-20261212-135056.json` (SHA256: 1cc495ccf6ae6fad368e9c274397a5045e5abd7d0efb0e0b4436cd87a13242b8). The original images and local evidence are not committed. New candidate tests must pass before commit. Independent validation remains pending; the remaining thermos/bottle error is not declared resolved.
