# Phase 6A — Review for 0.1.0-preview.38

**Readiness verdict — Awaiting commit review.** Local pre-commit verification passed at `0.1.0-preview.phase6a.review.1`. The two proposed release commits below require review before creation. Their commit IDs and official candidate hashes do not exist yet. Registry checks on 2026-12-04 found `preview.38` unused for all 18 IDs. [Registry evidence](../../../../Broiler.Documents.Codecs/test-results/phase6a-rc/preview38-registry.json)

## Proposed commit boundaries

| Repository and proposed commit | Included | Base revision |
|---|---|---|
| Core — `Prepare Core libraries for NuGet preview.38` | 93 paths covering the verified model, pagination, format codes and codec-contract changes, their tests, and package license inclusion | `4adbba448504abb18d89b33606667890c2cc4c24` |
| Codecs — `Prepare Codecs libraries for NuGet preview.38` | 269 paths covering library and shared-source fixes, library tests, four corpus verification paths, packaging metadata, format notes, and release notes. The new RTF warning and test are included. | `aafb4a7166ab5fd6d7c0106064b9c1f0224f5607` |

The Codecs selection carries six previously deleted codec-local files. Their implementations were consolidated into shared sources or existing helpers in the prior remediation. It also carries the 38 already-reviewed expectation changes from Phase 6A. The original baseline remains available with the Phase 6A evidence. This preparation made no additional changes to the corpus baseline.

Twenty-six pending CLI source and CLI test paths are outside these proposed commits. Forty-two audit documentation and index paths remain in the working trees for separate documentation review, including the prior architectural audits. The source review snapshots use the existing committed CLI solely as a corpus driver. No staged changes were present when the selection was prepared.

[File-by-file reconciliation and base revisions](../../../../Broiler.Documents.Codecs/test-results/phase6a-rc/pending-change-reconciliation.json) · [Core review snapshot hashes](../../../../Broiler.Documents.Codecs/test-results/phase6a-rc/Broiler.Documents-review-source-sha256.json) · [Codecs review snapshot hashes](../../../../Broiler.Documents.Codecs/test-results/phase6a-rc/Broiler.Documents.Codecs-review-source-sha256.json)

The proposed Git trees were computed in isolated indexes with the same line-ending policy as the working repositories. Both pass the staged whitespace check. No real index or branch was changed. The Core tree is `e853cad2a16e4e560d255003e5be2cde9c8025c8`. The Codecs tree is `6d37f7346556c057d2bb228914505ea8ad5518ff`. [Core patch](../../../../Broiler.Documents.Codecs/test-results/phase6a-rc/Broiler.Documents-preview38-review.patch) · [Codecs patch](../../../../Broiler.Documents.Codecs/test-results/phase6a-rc/Broiler.Documents.Codecs-preview38-review.patch) · [Proposed tree and patch hashes](../../../../Broiler.Documents.Codecs/test-results/phase6a-rc/proposed-git-trees.json)

## Accepted preview limitation

On RTF export a nested table becomes paragraphs within its outer cell. The writer emits the structured warning `rtf.table.nested` once per write and returns `Partial` with the written stream. The regression test exercises two nested grids, verifies the warning severity and status, reimports the outer grid and verifies all five text paragraphs in order, and checks that writing the flat document succeeds without the warning. The release notes and roadmap track the omitted nested structure for a future release. [RTF writer](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Rtf/RtfWriter.cs#L658) · [Regression test](../../../../Broiler.Documents.Codecs/src/tests/Broiler.Documents.Rtf.Tests/RtfTableTests.cs) · [Preview release notes](../../../../Broiler.Documents.Codecs/docs/releases/0.1.0-preview.38.md)

An independent consumer also checked the merged-heading and nested-table fixture. The input and output contain every nonempty text paragraph in order. The reimport includes one additional empty paragraph from the existing horizontal merge representation.

## Verified release requirements

- The working Core build inputs match the preceding validated source manifest. The only changes to previously hashed Codecs build inputs are the RTF warning and its regression test.
- Both solutions built in Release on Windows and Linux x64 and packed 18 libraries and 18 portable symbol packages per platform. All 18 passed API baseline validation. Package versions, internal dependency pins, matching compiled DLLs and portable PDBs, license text, README, icon, and metadata were checked. Review builds suppress SourceLink provenance because they are assembled from the proposed changes.
- On each platform, all 19 library suites ran with 6,287 passing tests, three expected Writer deployment guard skips and zero failures. The strict corpus, using the committed CLI built from the Codecs review snapshot, passed 4,858 checks, skipped 189 and failed zero against the existing Phase 6A expectations.
- The package-only consumers published and ran in managed, trimmed and NativeAOT modes with the diagnostic and text assertions active. The resolved package versions agreed on both platforms. The common closure has 18 candidate IDs and eight shared Broiler dependencies.

[Review artifact manifest and SHA-256 hashes](../../../../Broiler.Documents.Codecs/test-results/phase6a-rc/review-artifact-manifest.json) · [Windows hash list](../../../../Broiler.Documents.Codecs/test-results/phase6a-rc/windows/SHA256SUMS-review) · [Linux hash list](../../../../Broiler.Documents.Codecs/test-results/phase6a-rc/linux/SHA256SUMS-review) · [API baseline evidence](../../../../Broiler.Documents.Codecs/test-results/phase6a-rc/windows/api-compat/summary.txt)

## Remaining release blockers

- Approve the proposed commit boundaries. The manifest must name the actual immutable Core and Codecs revisions and hash the artifacts rebuilt from those clean revisions at `0.1.0-preview.38`.
- Use the exact Core `preview.38` packages in the Codecs restore and pack job. The checked-in Codecs dependency defaults currently point to `preview.36`. The review uses an isolated central-package override and leaves production defaults in place while the new Core version is unpublished.

## Recommended next publication action

After review, create the approved local commits and run the no-push gates on the exact revisions. Check SourceLink, all 18 manifests and portable symbols, strict corpus results, consumer publishes, and final hashes. Preserve the vetted artifacts. Publish only after a separate release decision, with Core available before the dependent Codecs packages. The existing `v*` tag workflow publishes, so a release tag is outside candidate preparation.

[Phase 6A completed validation and reproduction](phase6a-nuget-release-hardening.md) · [Windows strict corpus](../../../../Broiler.Documents.Codecs/test-results/phase6a-rc/windows/corpus.json) · [Linux strict corpus](../../../../Broiler.Documents.Codecs/test-results/phase6a-rc/linux/corpus.json) · [Windows consumer summary](../../../../Broiler.Documents.Codecs/test-results/phase6a-rc/windows/consumer-summary.txt) · [Linux consumer summary](../../../../Broiler.Documents.Codecs/test-results/phase6a-rc/linux/consumer/native-summary.txt)
