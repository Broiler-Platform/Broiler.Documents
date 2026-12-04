# Phase 4A Comprehensive Core Audit

**Complete.** Audited on 2026-12-03, Core source at `4adbba4` plus the current worktree. The worktree already included edits to FormatCodes link validation, its tests, and existing audit documentation. [File inventory](phase4a-file-inventory.md)

## Summary

Reviewed 150 of 150 runtime C# files across nine verified work units, covering 38,311 source lines. The final filesystem reconciliation found no missing or duplicate entries, line-count drift, or pending rows. The audit records 79 findings, including 10 High, 57 Medium, and 12 Low. Of these, 73 describe confirmed source behavior or contract gaps, four are potential risks, and two are compatibility or optional design items.

The first remediation batches address resource-admission decisions, hidden-note visibility, table and formula work bounds, and silent table or formula data loss. The [remediation roadmap](phase4a-remediation-roadmap.md) maps every finding ID to an implementation batch and lists decisions to resolve before changing compatibility-sensitive behavior.

## Scope and evidence

The four runtime projects contain 150 hand-authored C# files. The dependency direction is Model → Graphics, and Documents, FormatCodes, and Pagination → Model, with Pagination also consuming Graphics directly. Format parsing and policy specific to a codec stay with that codec. Public API freeze and architecture tests provide regression evidence for those constraints. This audit covers source, current tests, and relevant callers. Release tests on Windows and source review each have separate evidentiary value. [Core architecture](../../notes/architecture.md) · [Phase 1 Core report](phase1-architecture-audit-and-roadmap.md) · [Phase 2 Core consolidation](phase2-consolidation-report.md) · [Phase 3B final verification](../../../../Broiler.Documents.Codecs/docs/audits/2026-11-architecture-audit/phase3b-remediation-plan.md#final-release-verification)

Each confirmed source finding identifies an observable consequence or violated contract. Other findings identify their preconditions or the measurement still needed. Severity expresses potential impact under the stated conditions.

## U1 · Codec contract, metadata and input

Reviewed 26 files, including the complete stream adapter and spool state machine, byte limits, result and option envelopes, descriptor and probe validation, link rules, and metadata handling. Cross-checked the selection tests, stream and spool tests, metadata tests, public API guard, CLI selection caller, and DOCX and ODT metadata callers. The work unit contains the following findings.

### P4A-INPUT-001 · A failed spool can lose its prefix or leak an owned source

**Medium · Confirmed by source.** Both spool paths advance `_prefixConsumed` and consume the underlying stream before committing storage. Failure leaves the lazy input eligible for another spool, starting with the remaining bytes. The eager async factory also returns no owner when the await throws and does not dispose its abandoned input when `leaveOpen` is false. Use a defined faulted state for a failed lazy spool and dispose an unreturned owned input while preserving the original exception. Verify cancellation, I/O failure and exact disposal counts. [Sync spool](../../../src/Broiler.Documents/DocumentInput.cs#L601) · [Async spool](../../../src/Broiler.Documents/DocumentInput.cs#L726) · [Factory](../../../src/Broiler.Documents/DocumentInput.cs#L164) · [Existing normal-path test](../../../src/tests/Broiler.Documents.Tests/DocumentSpoolingTests.cs#L333)

### P4A-INPUT-002 · Spool policy can incur work above a read's materialization limit

**Medium · Confirmed by source.** `Materialize` can check the length up front for seekable input. A spool built from nonseekable input has no known length. `MaterializeCore` then spools up to policy quota before checking the per-call materialization limit. A small operation limit therefore admits unrelated spool I/O up to the larger quota. Reconcile both limits at the start of first materialization and define subsequent input state after a failed materialization. Explicit pre-spooling has its own policy ceiling. [Public preflight](../../../src/Broiler.Documents/DocumentInput.cs#L84) · [Sync caller](../../../src/Broiler.Documents/DocumentInput.cs#L902) · [Async caller](../../../src/Broiler.Documents/DocumentInput.cs#L915)

### P4A-INPUT-003 · Spool path and access controls depend on host integration

**Medium · Potential security risk.** The policy retains the host-provided directory verbatim and accepts a file prefix without a filename-component check. Spool creation combines these values and later opens by path again. On Unix it requests user-only permissions after creation and ignores failures. This is most relevant to hosts supplying configurable paths or directories shared with another principal. Resolve host configuration once, constrain the prefix, create with restrictive access, and define ownership of a directory used by orphan cleanup. Verify platform support on Windows and Linux. [Policy constructor](../../../src/Broiler.Documents/DocumentSpoolPolicy.cs#L59) · [Cleanup](../../../src/Broiler.Documents/DocumentSpoolPolicy.cs#L104) · [File creation](../../../src/Broiler.Documents/DocumentInput.cs#L851)

### P4A-INPUT-004 · Cancellation and bounded probing are inconsistent by entry point

**Medium · Confirmed by source.** `SelectAndRead` and `SelectAndReadAsync` both peek synchronously before cancellation admission. The async method calls the sync selection path again for no match or an unreadable match, running the same probes twice. The direct memory overload forwards all supplied bytes even when `MaxProbeBytes` is lower, unlike the stream routes. Check cancellation before probing and share the match disposition without reprobing. Review callers that deliberately pass larger prefixes before changing that overload's observable behavior. [Memory selection](../../../src/Broiler.Documents/DocumentCodecCatalog.cs#L67) · [Sync selection](../../../src/Broiler.Documents/DocumentCodecCatalog.cs#L95) · [Async selection](../../../src/Broiler.Documents/DocumentCodecCatalog.cs#L122) · [CLI caller](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Cli/Documents/DocumentIo.cs#L105) · [Positive async test](../../../src/tests/Broiler.Documents.Tests/DocumentContractTests.cs#L333)

### P4A-INPUT-005 · Legacy codec adapter misreports some failed operations

**Medium · Confirmed contract risk for derived codecs.** Base `Read(DocumentReadRequest)` classifies every `DocumentException` as oversized input, though `DocumentException` permits unrelated read errors. Base `Write(DocumentWriteRequest)` maps a cancellation thrown by the delegated stream override to `NotStarted`, even when the stream contract permits the override to emit a prefix first. Review inherited callers before changing diagnostics. Distinguish exact limits and unknown or partial destination state within the existing result model. [Read adapter](../../../src/Broiler.Documents/DocumentCodec.cs#L67) · [Write adapter](../../../src/Broiler.Documents/DocumentCodec.cs#L94) · [NotStarted factory](../../../src/Broiler.Documents/DocumentWriteResult.cs#L80)

### P4A-META-001 · Timestamp conversion erases precision and can infer missing fields

**Medium · Confirmed model limitation.** This carries forward `P1-018`. General .NET parsing admits a wider grammar than W3C-DTF, while the result records a date value and offset presence only. Writer formatting always emits seconds and drops fractional seconds, so reduced precision cannot roundtrip. A strict parser and a representation or diagnostic for precision require a compatibility decision. Compare with format-specific metadata parsing before adopting one shared policy. [Parser and formatter](../../../src/Broiler.Documents/DocumentTimestamp.cs#L31) · [Date representation](../../../src/Broiler.Documents/DocumentMetadata.cs#L19) · [DOCX caller](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Docx/DocxMetadata.cs#L151) · [ODT caller](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Odt/OdtMetadata.cs#L298) · [W3C date and time profile](https://www.w3.org/TR/NOTE-datetime#formats)

### P4A-INPUT-006 · Spool initialization lacks a shared synchronization boundary

**Low · Potential concurrency risk.** The sync path uses a single object lock. Async materialization and disposal can separately mutate the same prefix, file path, and completion fields. The public comments describe serial ownership and replay behavior without a thread-safety guarantee. Clarify the supported usage and avoid concurrent access through shared caller paths before introducing synchronization. [Sync initialization](../../../src/Broiler.Documents/DocumentInput.cs#L601) · [Async initialization](../../../src/Broiler.Documents/DocumentInput.cs#L726) · [Disposal](../../../src/Broiler.Documents/DocumentInput.cs#L928)

## U2 · Conversion resources and ownership

Reviewed all nine resource files. Traced builder admission, continuation, binding and ownership, and consumption in CLI editing, ODT writing, and Markdown import and export. The policy tests cover payload substitution, continuation and explicit transfer refusal.

### P4A-RES-001 · A payload cache collapses distinct admission requests

**High · Confirmed contract defect under request-sensitive policies.** `Admit` returns the first entry indexed by binding before asking the policy about the new request. Binding includes content and the resource's technical identity. The policy can distinguish provenance, disposition, name and source format, and the cache includes none of them. `Rekey` delegates to this same lookup even though its contract calls for a fresh policy decision. Both an earlier allowance and an earlier refusal can be reused for a different request. Key admission by the complete decision context and keep stable payload checking at export. Explicitly document grandfathering on `Continuing` separately from new admissions. [Admission](../../../src/Broiler.Documents/Resources/DocumentConversionContextBuilder.cs#L106) · [Rekey](../../../src/Broiler.Documents/Resources/DocumentConversionContextBuilder.cs#L195) · [Policy inputs](../../../src/Broiler.Documents/Resources/DocumentResourcePolicy.cs#L24) · [CLI continuation](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Cli/Commands/DocumentCommands.cs#L174) · [Existing resource tests](../../../src/tests/Broiler.Documents.Tests/DocumentConversionContextTests.cs#L137)

### P4A-RES-002 · Font resource retains mutable caller-owned storage

**Medium · Confirmed ownership gap, race impact depends on callers.** `DocumentFontResource` saves the supplied `ReadOnlyMemory<byte>` directly. Read-only access through one view leaves the original owner able to modify its array. Binding hashes current bytes and can detect a prior change, but a check and subsequent consumption do not share an owned immutable snapshot. The set freezes membership only. Document lifetime obligations or snapshot program data at the ownership boundary. Measure large font allocations before introducing any digest cache. [Font constructor](../../../src/Broiler.Documents/Resources/DocumentFontResource.cs#L36) · [Font set construction](../../../src/Broiler.Documents/Resources/DocumentFontSet.cs#L43) · [Font binding](../../../src/Broiler.Documents/Resources/DocumentResourceBinding.cs#L145) · [Embedding check](../../../src/Broiler.Documents/Resources/DocumentFontEmbedding.cs#L48)

### P4A-RES-003 · Repeated resource gates rehash full payloads

**Low · Confirmed work, benefit unmeasured.** `TryTakeEncodedBytes` hashes before checking whether an ID permits the requested operation. A refusal then hashes the same payload again in `ExplainDenial`. Repeated picture occurrences reach the same path through writers. Share the denial computation or preflight permission before digesting. Evaluate payload-identity caching only after verifying immutable storage and measuring repeated-image documents. [Gate](../../../src/Broiler.Documents/Resources/DocumentResourceGate.cs#L37) · [Binding call path](../../../src/Broiler.Documents/Resources/DocumentConversionContext.cs#L145) · [Digest](../../../src/Broiler.Documents/Resources/DocumentResourceBinding.cs#L195) · [ODT writer](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Odt/OdtWriter.cs#L1575)

## U3 · Formatting-code projection and edit validation

Reviewed all ten runtime files, including the canonical token builder and grammar, document-to-display mapping, limits, and edit intent creation and validation. Checked the matching projection, mapping, robustness and edit test suites and compared newline handling with the model.

### P4A-FC-001 · Shape lookup repeats across paragraphs

**Medium · Confirmed algorithm.** `Project` calls `EmitAnchoredShapes` once per paragraph. That method scans all shapes, including shapes anchored elsewhere. Work is O(paragraphs × shapes) even when output is small. The synchronous/background policy counts only paragraph and run work. Group shape indices once by clamped paragraph, preserving the original index order and removal intents. Verify shape-heavy input and benchmark the background threshold independently. [Projection loop](../../../src/Broiler.Documents.FormatCodes/FormatCodeProjector.cs#L24) · [Shape emission](../../../src/Broiler.Documents.FormatCodes/FormatCodeProjector.cs#L500) · [Background threshold](../../../src/Broiler.Documents.FormatCodes/FormatCodeProjectionPolicy.cs#L16)

### P4A-FC-002 · Projection limits run after avoidable scanning and copying

**Medium · Confirmed algorithm.** One uninterrupted literal span is scanned and sliced before the builder can reject it for exceeding the output limit. The literal loop also has no cancellation checkpoint until the scan finishes. Selected text-frame preview concatenates and normalizes all nested paragraph text before taking its first 80 UTF-16 units. Bound intermediate work by output or preview quota during construction and preserve scalar boundaries in previews. [Literal scan](../../../src/Broiler.Documents.FormatCodes/FormatCodeProjector.cs#L289) · [Shape preview](../../../src/Broiler.Documents.FormatCodes/FormatCodeProjector.cs#L576) · [Quota check](../../../src/Broiler.Documents.FormatCodes/FormatCodeProjector.cs#L749)

### P4A-FC-003 · Reverse caret lookup is linear in all tokens

**Low · Confirmed algorithm, practical cost unmeasured.** `MapDocumentPosition` checks both ends of every token and separately handles interior linear mappings. Its counterpart uses binary search. Pending-style projection also invokes the full scan. Benchmark large projected documents before restructuring the source lookup. Preserve earliest/latest affinity across coincident formatting boundaries. [Document lookup](../../../src/Broiler.Documents.FormatCodes/FormatCodeProjection.cs#L39) · [Display lookup](../../../src/Broiler.Documents.FormatCodes/FormatCodeProjection.cs#L161) · [Pending overlay](../../../src/Broiler.Documents.FormatCodes/FormatCodeProjector.cs#L399) · [Affinity tests](../../../src/tests/Broiler.Documents.FormatCodes.Tests/FormatCodeProjectionMappingTests.cs#L8)

### P4A-FC-004 · FormatCodes link policy still differs on fragment targets

**Low · Unresolved compatibility contract.** The current Phase 2 edit rejects unpaired surrogates, while the validator still admits empty removal and absolute HTTP(S)/mailto only. The shared Documents predicate separately admits valid fragment targets. This is the remaining part of `P1-016`. Confirm that FormatCodes users require fragment editing and whether the model should own a shared internal rule before adding a dependency or changing admission. [FormatCodes validator](../../../src/Broiler.Documents.FormatCodes/FormatCodeEditIntent.cs#L192) · [FormatCodes target rule](../../../src/Broiler.Documents.FormatCodes/FormatCodeEditIntent.cs#L244) · [Shared fragment rule](../../../src/Broiler.Documents/DocumentLinkTarget.cs#L112)

## Current validation baseline

Fresh Windows Release rebuild succeeded without warnings or errors. All four test assemblies ran, with 1,204 passed, zero failed, and zero skipped. Logs and TRXs are under `test-results/phase4a`. NativeAOT publishing and Linux execution have yet to be verified in this phase.

## U6 · Fonts, Unicode and paragraph composition

Reviewed the 17 files covering metadata reads, font source and metric ownership, Unicode boundary classification, scalar and symbol handling, tab geometry, shaping records, and greedy composition. Checked pagination font measurements, wrapping, CLI font discovery, the PDF adapter and existing font and Unicode tests.

### P4A-FONT-001 · A resolved font survives remapping

**Medium · Confirmed by source.** The operation service checks `_cache` before explicit mappings, discovery and fallback. Explicit registration, directory registration and `SetHostFallback` leave old resolutions in that cache. A lookup performed before a new mapping can continue to return the old fallback. Case-sensitive cached keys also disagree with case-insensitive mapping dictionaries and can disagree after remapping. Define mutation and cache invalidation together. Verify lookup, remap and subsequent lookup through the same pagination adapter. [Mapping and fallback setters](../../../src/Broiler.Documents.Model/Fonts/DocumentFontService.cs#L44) · [Cache lookup](../../../src/Broiler.Documents.Model/Fonts/DocumentFontService.cs#L131) · [Key](../../../src/Broiler.Documents.Model/Fonts/DocumentFontService.cs#L322) · [Metric caller](../../../src/Broiler.Documents.Pagination/Fonts/PaginationFontAdapter.cs#L24)

### P4A-FONT-002 · Collection face metadata and glyph measurement can diverge

**Medium · Confirmed routing mismatch.** Directory indexing saves per-face metadata and a collection face index. `CreateFace` loads the font program by file path alone, but uses the selected face's metadata and index for identity and metric conversion. The call has no way to communicate a nonzero face index. A collection can therefore fall back or combine incompatible metrics when its glyph loader resolves a different face. Check the Graphics loader's supported face-index API and confirm with a multi-face fixture before changing behavior. [Directory registration](../../../src/Broiler.Documents.Model/Fonts/DocumentFontService.cs#L113) · [Load and identity](../../../src/Broiler.Documents.Model/Fonts/DocumentFontService.cs#L247) · [Advance and scaling](../../../src/Broiler.Documents.Model/Fonts/ResolvedFontFace.cs#L97) · [OpenType collection layout](https://learn.microsoft.com/typography/opentype/spec/otff)

### P4A-FONT-003 · Metadata range validation and read budgets are inconsistent

**Medium · Confirmed by source.** The table-directory check adds two unsigned 32-bit values before comparing them to the stream length. The name parser bounds records against the declared table but tests the referenced strings against the full file. `ReadFromBytes` copies the entire memory before checking the size cap, and `Read` touches `Length` before validating seek support. Use checked or subtractive ranges tied to the correct container and apply the input ceiling before copying. Define how a nonseekable stream is declined. [Stream gate](../../../src/Broiler.Documents.Model/Fonts/FontMetadataReader.cs#L60) · [Table validation](../../../src/Broiler.Documents.Model/Fonts/FontMetadataReader.cs#L105) · [Memory path](../../../src/Broiler.Documents.Model/Fonts/FontMetadataReader.cs#L270) · [Name values](../../../src/Broiler.Documents.Model/Fonts/FontMetadataReader.cs#L335) · [OpenType naming table](https://learn.microsoft.com/typography/opentype/spec/name)

### P4A-TEXT-001 · Scalar readers can throw when the model contains isolated UTF-16 surrogates

**Medium · Confirmed by source.** The model and formatting projection can represent ill-formed UTF-16. The font measurer, grapheme accessor and script scan call `char.ConvertToUtf32` directly and can throw where they encounter an isolated surrogate. Affected paths include pagination width measurement and boundary classification. Agree on a replacement policy that preserves source offsets while avoiding partial layout failure. [Font measurement](../../../src/Broiler.Documents.Model/Fonts/ResolvedFontFace.cs#L104) · [Grapheme accessor](../../../src/Broiler.Documents.Model/Text/GraphemeCluster.cs#L42) · [Boundary scan](../../../src/Broiler.Documents.Model/Text/UnicodeBoundaryClassifier.cs#L122) · [Script scan](../../../src/Broiler.Documents.Model/Text/ShapedTextContract.cs#L122) · [FormatCodes recovery](../../../src/Broiler.Documents.FormatCodes/FormatCodeProjector.cs#L368)

### P4A-TEXT-002 · Oversized-token splits can spill into narrower following bands

**Medium · Confirmed by source.** The compose loop requests all pieces from the splitter using the first row's width. On a flush it changes the row width but appends the previous split result as-is, even when the next empty row is narrower. Pagination can provide different widths for adjacent lines around obstacles. Split against each current band and retain offsets and grapheme boundaries. [Compose loop](../../../src/Broiler.Documents.Model/Text/ParagraphComposer.cs#L69) · [Pagination caller](../../../src/Broiler.Documents.Pagination/LineWrapper.cs#L36)

### P4A-FONT-004 · Concurrent lookup and disposal are underspecified

**Low · Potential concurrency risk.** The face cache is concurrent, but resolution also updates a plain hash set and lists. Registration and disposal are outside any shared lifecycle boundary. The service is operation-scoped and the reviewed callers offer no evidence of shared concurrent use. Document serial use or define a deliberate synchronization boundary if the host requires concurrent measurement. [Mutable state](../../../src/Broiler.Documents.Model/Fonts/DocumentFontService.cs#L19) · [Resolution](../../../src/Broiler.Documents.Model/Fonts/DocumentFontService.cs#L131) · [Disposal](../../../src/Broiler.Documents.Model/Fonts/DocumentFontService.cs#L207)

## U5 · Page and shape model, running content and exclusions

Reviewed 23 files covering page and section identity, shape placement and image/fill geometry, running bands, pagination contracts, and the exclusion kernel and adapters. Traced page and band consumers in Pagination, wrap contour import in DOCX, and existing layout and picture mapping cases.

### P4A-GEOM-001 · A running band with only tables is omitted by band detection

**Medium · Confirmed contract inconsistency.** The model stores tables independently on each running band, and the public setters can receive tables without paragraphs or shapes. `IsEmpty`, `HasAnyHeader` and `EffectiveIndex` inspect only paragraphs and shapes. For an even running band carrying only tables, the effective tables accessor can select default tables instead. Define validity of table-only bands and use one presence rule for fallback and emptiness. Tests should include empty first bands, inherited links and default/even selection. [Running band detection](../../../src/Broiler.Documents.Model/RunningContent.cs#L119) · [Effective tables](../../../src/Broiler.Documents.Model/RunningContent.cs#L189) · [Presence test](../../../src/Broiler.Documents.Model/RunningContent.cs#L268) · [Pagination consumer](../../../src/Broiler.Documents.Pagination/DocumentLayout.cs#L2361)

### P4A-GEOM-002 · Polygon wrap band construction has a quadratic path

**Medium · Confirmed algorithm.** `PolygonBands` sorts distinct vertical levels, then revisits every edge for every consecutive pair. The inner sampling creates a two-item array for each intersecting edge. A detailed contour can cause work proportional to the product of vertices and levels before text layout begins. Check contour admission at the importing codec and benchmark a bounded ordinary contour. An edge sweep or a declared simplification budget should preserve layout semantics for common contours. [Polygon construction](../../../src/Broiler.Documents.Model/TextWrapExclusions.cs#L139) · [DOCX caller](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Docx/DocxReader.cs#L2090)

### P4A-GEOM-003 · Direct clearance depends on obstacle insertion order

**Medium · Confirmed by source.** `DeepestLowerEdge` advances the candidate top as it scans obstacles. It does not revisit earlier entries that the new candidate intersects. `ResolveLine` has a bounded retry loop, while `TextWrapExclusions.PushBelow` forwards a single scan. Check the latter API's callers and require a traversal order or iterate to stable clearance under a documented work limit. A reversed pair of ordinary adjacent boxes is sufficient to verify behavior. [Clearance scan](../../../src/Broiler.Documents.Model/Exclusions/ExclusionBandQueryEngine.cs#L164) · [Public adapter](../../../src/Broiler.Documents.Model/TextWrapExclusions.cs#L285)

### P4A-GEOM-004 · Shape contour ownership remains shared

**Medium · Confirmed model ownership gap.** `WrapPolygon` and `OutlinePaths` accept read-only interfaces but retain the supplied collections. `WithPlacement` and the picture-mapping clone share them. Host mutation therefore changes geometry of previously published shapes and can race page layout. Freeze the outer and inner collections at construction or document explicit caller ownership before changing compatibility. The existing picture test checks identity preservation, so review that requirement before choosing a snapshot point. [Contour properties](../../../src/Broiler.Documents.Model/DocumentShape.cs#L247) · [Placement copy](../../../src/Broiler.Documents.Model/DocumentShape.cs#L458) · [Existing identity test](../../../src/tests/Broiler.Documents.Model.Tests/RichTextDocumentPicturesTests.cs#L80)

### P4A-GEOM-005 · Standard paper sizes remain a deferred design choice

**Low · Optional consolidation.** `PageGeometry` exposes A4 and neutral dimensions. Other defaults are still owned by individual writers and hosts and can differ in margins and units as well as paper size. This part of `P1-018` is separate from the timestamp fidelity defect. Inventory matching physical sizes, then decide whether a shared size lookup is warranted without changing format defaults or adding public constants solely for deduplication. [Page geometry](../../../src/Broiler.Documents.Model/PageGeometry.cs#L74) · [Example ODT fallback](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Odt/OdtWriter.cs#L2209)

## U9 · Painting, drawing adapters and resource use

Reviewed ten files covering the page painter, image store, drawing bridge, inventory and shaping manifest, and both font adapters. Cross-checked the public painting paths and the CLI rasterizer, pagination's paint tests and Graphics resource usage.

### P4A-PAINT-001 · A refused drawing-layer push can still pop a retained layer

**Medium · Confirmed by source.** `Replay` declines clip and transform pushes after their respective depth caps. It still treats the later corresponding restore as a retained layer pop whenever the counter is positive. Valid outer state can be lost when a stream exceeds a cap. Keep suppressed-layer accounting, or use one documented structured failure and balanced unwind policy. Check the target display list's cross-kind nesting rules when selecting restoration behavior. [Clip handling](../../../src/Broiler.Documents.Pagination/Drawing/DisplayListBridge.cs#L154) · [Transform handling](../../../src/Broiler.Documents.Pagination/Drawing/DisplayListBridge.cs#L183) · [Current stack reconciliation](../../../src/Broiler.Documents.Pagination/Drawing/DisplayListBridge.cs#L259)

### P4A-PAINT-002 · Page painting can leave an external render list unbalanced on exception

**Medium · Confirmed by source.** The public render-list overload accepts a caller's image resolver. Several branches push clips or transforms before rendering without a finally-guard. Failures from the resolver or text/layout paths can leave the supplied list inside a clip or transform. Other branches already protect the enclosing transform with finally. Adopt the same balance discipline and explicitly describe partial command-list ownership. [Public overload](../../../src/Broiler.Documents.Pagination/DocumentPagePainter.cs#L93) · [Protected shape transform](../../../src/Broiler.Documents.Pagination/DocumentPagePainter.cs#L181) · [Clipped fill](../../../src/Broiler.Documents.Pagination/DocumentPagePainter.cs#L1276) · [Clipped line](../../../src/Broiler.Documents.Pagination/DocumentPagePainter.cs#L1386) · [CLI caller](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Cli/Rendering/DocumentRasterizer.cs#L37)

### P4A-PAINT-003 · Drawing work can expand far beyond shape and table counts

**Medium · Confirmed algorithm.** Ellipse painting replays the complete fill for each of 128 strips. A non-linear gradient emits 128 × 128 primitives per replay, which is 2,097,152 fill rectangles before evaluating the clips for a single ellipse. The table painter also searches the whole page's cell list repeatedly for each cell's shared edges, including pages without visible borders. Budget emitted draw commands and measure representative ellipses and dense tables. Reuse an edge index if it preserves existing border arbitration. [Ellipse strip loop](../../../src/Broiler.Documents.Pagination/DocumentPagePainter.cs#L234) · [Gradient grid](../../../src/Broiler.Documents.Pagination/DocumentPagePainter.cs#L1304) · [Table edge probes](../../../src/Broiler.Documents.Pagination/DocumentPagePainter.cs#L851)

### P4A-PAINT-004 · Image store can repopulate after disposal

**Medium · Confirmed lifetime defect.** `Dispose` clears retained bitmaps once. `Bitmap` and `Handle` can still call `GetOrDecode` after disposal and repopulate the dictionary, and subsequent disposal returns immediately. `Handle` also caches a single handle per image, regardless of renderer instance. Establish the post-dispose contract and verify the Graphics handle's renderer affinity before changing its cache key. [Public image access](../../../src/Broiler.Documents.Pagination/ImageStore.cs#L82) · [Disposal](../../../src/Broiler.Documents.Pagination/ImageStore.cs#L106) · [Repopulation](../../../src/Broiler.Documents.Pagination/ImageStore.cs#L118)

### P4A-PAINT-005 · Width-limited font fitting can split a surrogate pair

**Medium · Confirmed by source.** The width-limited bridge adds advances per UTF-16 code unit and returns the number of units consumed. It can stop between surrogate halves. The full-string bridge instead measures scalar code points, so width and fitted length can also disagree. Use grapheme boundaries for legal cut positions while keeping the result in existing UTF-16 coordinates. Verify supplementary characters, combining sequences and the existing overwide-first-unit policy. [Limited measurement](../../../src/Broiler.Documents.Pagination/Fonts/LayoutFontAdapter.cs#L121) · [Full measurement](../../../src/Broiler.Documents.Pagination/Fonts/LayoutFontAdapter.cs#L103) · [Shared splitter](../../../src/Broiler.Documents.Model/Text/ParagraphComposer.cs#L125)

### P4A-PAINT-006 · Replay inventory overstates border and polygon fidelity

**Low · Confirmed behavior/documentation mismatch.** `BridgedBorder` carries four radii and the inventory describes rounded corners. The bridge emits only axis-aligned rectangular bands. Its polygon implementation always uses a fan from vertex zero and can fill outside a concave outline. Confirm the adapter's producer constraints. Document the subset or diagnose unsupported geometry before expanding the visual implementation. [Inventory](../../../src/Broiler.Documents.Pagination/Drawing/DisplayListInventory.cs#L82) · [Border replay](../../../src/Broiler.Documents.Pagination/Drawing/DisplayListBridge.cs#L280) · [Polygon replay](../../../src/Broiler.Documents.Pagination/Drawing/DisplayListBridge.cs#L406)

## Compatibility validation checkpoint

All four runtime projects built with `IsAotCompatible=true` using SDK 10.0.404 and cached packages, with zero warnings and errors. A temporary Windows x64 smoke harness references and roots all four runtime assemblies. Both publish attempts compiled the harness but stopped in ILLink `ComputeManagedAssemblies` with `MSB4216` and follow-on `MSB4027`. The current MSBuild process could not create or connect to its .NET x64 task host. There is no native executable result. Logs and the harness are under `test-results/phase4a`. Linux execution remains unverified.

## U7 checkpoint · Typed workbook and table topology

Reviewed 14 of 18 files. This pass covers the typed worksheet model, validation, conditional formatting and filters, table positions and soft breaks, and both topology adapters and their map. Traced workbook projection through XLSX, ODS and XLS and reconciled `P1-017` against current write paths. Cell formatting, DocumentTable editing, TableGrid, and the formula engine remain pending.

### P4A-SHEET-001 · Workbook model conversion loses type, alignment and empty text lines

**Medium · Confirmed by source.** The table-free fallback in `FromRichTextDocument` infers types from paragraph text and constructs cells without the paragraph's font or alignment. XLSX and ODS still call that fallback. In the table path, the cell text join emits a newline only after the builder holds text, dropping leading empty lines from the cell. Keep a testable distinction between inferred spreadsheet values and literal text. Establish whether existing users rely on the inference before changing its default. Treat the possible common read-result type from `P1-017` as a separate optional API decision. [Projection fallback](../../../src/Broiler.Documents.Model/Spreadsheets/SpreadsheetModel.cs#L407) · [Cell join](../../../src/Broiler.Documents.Model/Spreadsheets/SpreadsheetModel.cs#L451) · [XLSX writer](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Xlsx/XlsxWriter.cs#L26) · [ODS writer](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Ods/OdsWriter.cs#L25)

### P4A-SHEET-002 · Typed-to-rich projection can collapse sparse row coordinates

**Medium · Confirmed representational loss.** Typed worksheets expose logical row indices and can omit empty rows. `ToRichTextDocument` walks that enumeration, adding one rich table row per materialized row. The reverse projection assigns indices from zero in rich table order. An ordinary sparse sheet can therefore lose gaps, with potential changes to coordinates referenced by formulas and validation. Phase 3B retained sparse coordinates in the typed ODS route. Decide how to carry row indices through the rich projection or surface the loss without materializing large empty ranges. [Typed row index](../../../src/Broiler.Documents.Model/Spreadsheets/SpreadsheetModel.cs#L76) · [Projection](../../../src/Broiler.Documents.Model/Spreadsheets/SpreadsheetModel.cs#L277) · [Reverse projection](../../../src/Broiler.Documents.Model/Spreadsheets/SpreadsheetModel.cs#L440) · [ODS caller](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Ods/OdsReader.cs#L424)

### P4A-SHEET-003 · Workbook snapshots retain mutable collections

**Medium · Confirmed ownership gap.** Rows retain the caller's cell list. Worksheets retain row and column-width lists, with further init-only lists for columns and rules. Filters and conditional formatting also retain caller lists. Mutation after construction changes prior snapshots, even though the workbook copies the outer sheet list. Define which builders own mutable lists and snapshot at publication boundaries. Measure duplicate copying in codecs that already freeze their outputs. [Row](../../../src/Broiler.Documents.Model/Spreadsheets/SpreadsheetModel.cs#L97) · [Worksheet](../../../src/Broiler.Documents.Model/Spreadsheets/SpreadsheetModel.cs#L217) · [Filter](../../../src/Broiler.Documents.Model/Spreadsheets/SpreadsheetAutoFilter.cs#L18) · [Conditional rules](../../../src/Broiler.Documents.Model/Spreadsheets/ConditionalFormatting.cs#L80) · [Validation ranges](../../../src/Broiler.Documents.Model/Spreadsheets/DataValidation.cs#L49)

### P4A-TABLE-001 · Topology can report a cell range it never assigned

**Medium · Confirmed invariant defect.** `Build` finds a free anchor and records the requested rectangle. During slot population it skips occupied addresses and stops at the slot limit. The recorded range can then contain a hole, and dimension clamping can also leave recorded slots outside public bounds. Query, seam and adjacent-cell consumers need a coherent placement disposition. Admit complete normalized rectangles or expose an explicit partial outcome. Preserve first ownership and check the CSS and DocumentTable adapter semantics separately. [Topology build](../../../src/Broiler.Documents.Model/Tables/TableTopologyMap.cs#L247) · [Bounds in lookup](../../../src/Broiler.Documents.Model/Tables/TableTopologyMap.cs#L57) · [DocumentTable adapter](../../../src/Broiler.Documents.Model/Tables/DocumentTableTopologyAdapter.cs#L16) · [CSS seam consumer](../../../src/Broiler.Documents.Model/Tables/CssTableTopologyAdapter.cs#L160)

### P4A-TABLE-002 · Topology quotas do not bound all retained and generated work

**Medium · Confirmed algorithm.** The CSS adapter materializes all source rows before applying row bounds. The map can retain placement/range entries after the slot quota stops slot construction. Edge enumeration walks all logical boundaries and `EnumerateAllEdges` retains two full lists as it creates a third. Tighten admission and benchmark sparse and merged tables before changing public enumeration semantics. [CSS intake](../../../src/Broiler.Documents.Model/Tables/CssTableTopologyAdapter.cs#L56) · [Map placement](../../../src/Broiler.Documents.Model/Tables/TableTopologyMap.cs#L261) · [Edge lists](../../../src/Broiler.Documents.Model/Tables/TableTopologyMap.cs#L159)

## U8 checkpoint · Pagination entry points, wrapping and sheet projection

Reviewed eight of nine files, covering pagination and artifact lifetime, public layout values, source geometry, token construction, sheet printing and wrapping. Checked `DocumentLayout.Layout` admission and relevant call sites, shared versus legacy composition and existing source-geometry and sheet-printing tests. Full inspection of `DocumentLayout.cs` remains pending.

### P4A-LAYOUT-001 · Pagination observes cancellation only outside layout

**Medium · Confirmed by source.** The token is checked before entry and after the synchronous `DocumentLayout.Layout` call. The layout method accepts no token and can construct many pages before the second check. Introduce cooperative checks through internal layout work, keeping the public signature and disposal of abandoned images. Coordinate these with any page or geometry work limits confirmed by the remaining `DocumentLayout` review. [Pagination entry point](../../../src/Broiler.Documents.Pagination/DocumentPaginator.cs#L81) · [Layout entry point](../../../src/Broiler.Documents.Pagination/DocumentLayout.cs#L215)

### P4A-LAYOUT-002 · Source geometry repeatedly measures growing text prefixes

**Medium · Confirmed algorithm.** The linear source-map path slices and measures an expanding string prefix for each display cluster. It also optionally rescans that prefix for justification spaces. Long pieces can generate quadratic text work and allocation on the first geometry query. The per-piece lazy cache only saves subsequent queries. Profile common UI queries and consider prefix advances or one shaped measure, preserving kerning and existing bidirectional geometry. [Prefix loop](../../../src/Broiler.Documents.Pagination/LayoutSourceMap.cs#L101) · [Lazy cache](../../../src/Broiler.Documents.Pagination/LayoutTypes.cs#L109) · [Existing geometry tests](../../../src/tests/Broiler.Documents.Pagination.Tests/DocumentLayoutSourceGeometryTests.cs#L122)

### P4A-LAYOUT-003 · Oversized-token reflow drops synthetic oblique state

**Medium · Confirmed by source.** The `Retext` factory copies the source font, colors and styles after a split, but omits the constructor's `oblique` argument. In the painter this flag determines whether to synthesize italic shear. A wrapped piece can lose that treatment compared with the same unsplit text. Test an overwide italic run using a fallback that requires synthesis. The variable-width split risk in `P4A-TEXT-002` also applies to the legacy branch. [Splitting](../../../src/Broiler.Documents.Pagination/LineWrapper.cs#L357) · [Replacement piece](../../../src/Broiler.Documents.Pagination/LineWrapper.cs#L401) · [Painter](../../../src/Broiler.Documents.Pagination/DocumentPagePainter.cs#L1472)

### P4A-LAYOUT-004 · Sheet strips lose fields and repeatedly scan every row

**Medium · Confirmed by source.** `SheetPrinting.Lay` rebuilds rows, cells, tables and then the document, omitting some carried metadata including row visibility and wrap-text state. For each horizontal strip, `RowsOf` rescans every row's cells. First verify rendering impact and preserve relevant fields, then measure wide sheets before introducing a strip index. For overlapping model ranges verify placement bounds before copying. [New document](../../../src/Broiler.Documents.Pagination/SheetPrinting.cs#L79) · [Rebuilt cells and rows](../../../src/Broiler.Documents.Pagination/SheetPrinting.cs#L155) · [Per-strip scan](../../../src/Broiler.Documents.Pagination/SheetPrinting.cs#L209) · [Regression suite](../../../src/tests/Broiler.Documents.Pagination.Tests/DocumentLayoutSheetPrintingTests.cs#L9)

### P4A-LAYOUT-005 · Published layout collections expose mutable builder lists

**Medium · Confirmed ownership gap.** `LayoutLine.Pieces` and `LayoutPage.Lines`, `Shapes` and `Cells` expose underlying lists directly through read-only interfaces. Callers can cast them to their concrete types. Changes can invalidate data used for later painting, particularly after `PaginatedDocument` has cached rendered pages. Freeze or wrap once at publication and clarify whether source-map lazy evaluation is supported concurrently. [Line list](../../../src/Broiler.Documents.Pagination/LayoutTypes.cs#L133) · [Page lists](../../../src/Broiler.Documents.Pagination/LayoutTypes.cs#L413) · [Render cache](../../../src/Broiler.Documents.Pagination/DocumentPaginator.cs#L157)

## U4 checkpoint · Paragraph snapshots, style values and picture mapping

Reviewed 20 of 28 files in this unit. This pass covers paragraph edits and normalized runs, position and transaction values, style and tab records, picture traversal and style references. Traced picture rebinding from the CLI and the model picture tests, source geometry handling, and paragraph and formatting call sites. Full document/editor operations, list machinery, notes, defaults, inline image handling and revisions remain pending.

### P4A-MODEL-001 · A caller can mutate the backing array of immutable model snapshots

**Medium · Confirmed by source.** `RichTextParagraph.Create` and normalization place a `StyleRun[]` directly behind `Runs`. `RichTextDocument.Paragraphs` similarly exposes its underlying array through a read-only interface. A cast restores writable access. Those arrays are assumed stable by shared snapshots, rendering and undo. Wrap the backing storage at publication while retaining sharing and public property types. Include paragraph-run consistency and undo isolation in tests. [Paragraph storage](../../../src/Broiler.Documents.Model/RichTextParagraph.cs#L16) · [Run array](../../../src/Broiler.Documents.Model/RichTextParagraph.cs#L66) · [Document storage](../../../src/Broiler.Documents.Model/RichTextDocument.cs#L17) · [Transaction snapshots](../../../src/Broiler.Documents.Model/RichTextTransaction.cs#L13)

### P4A-MODEL-002 · Tab leader truncation can create invalid UTF-16

**Medium · Confirmed by source.** The tab-stop constructor retains only a single UTF-16 code unit from a nonempty leader. A valid supplementary character therefore becomes an isolated high surrogate. The painter measures and repeats the stored leader. Keep one valid scalar or grapheme and verify importer compatibility with ordinary leaders before changing the public behavior. [Leader normalization](../../../src/Broiler.Documents.Model/ParagraphTabStops.cs#L20) · [Painter](../../../src/Broiler.Documents.Pagination/DocumentPagePainter.cs#L1440)

### P4A-MODEL-003 · Repeated style-reference fields rescan the document

**Low · Confirmed algorithm, practical cost unmeasured.** Each field call scans from the first paragraph, creates an intermediate builder per paragraph, and may repeat the search under a case-insensitive comparison. Pagination resolves these fields per page during layout. Benchmark many pages with running style-reference fields and reuse a per-layout index only if it preserves exact-case precedence, before/after fallback and first/last-on-page ordering. [Search](../../../src/Broiler.Documents.Model/StyleReferenceField.cs#L57) · [Per-paragraph work](../../../src/Broiler.Documents.Model/StyleReferenceField.cs#L98) · [Layout caller](../../../src/Broiler.Documents.Pagination/DocumentLayout.cs#L4962)

## U4 checkpoint · Notes, numbering, defaults, revisions and images

Six additional files reviewed. `RichTextDocument.cs` and `RichTextEditor.cs` are the two remaining full-file reads in the unit. This checkpoint includes downstream code inspection where the current report identifies a specific call site.

### P4A-LIST-001 · A list label can consume work proportional to a caller-supplied ordinal

**High · Confirmed algorithm and format input route.** Several repeated-letter formats generate a label whose length grows linearly with the ordinal. The counter also increments an unrestricted integer and the legacy fallback grows its counter list to the stated indentation level. DOCX imports list starts as integers and can reach the same repeated-letter formatter during layout. Use a documented presentation budget for labels and a bounded legacy depth policy. Preserve representative numbering strings under those limits. No resource-exhaustion input was executed. [Counter increment](../../../src/Broiler.Documents.Model/ListNumberer.cs#L110) · [Legacy growth](../../../src/Broiler.Documents.Model/ListNumberer.cs#L203) · [Repeated letters](../../../src/Broiler.Documents.Model/ListNumberer.cs#L376) · [DOCX numbering import](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Docx/DocxNumbering.cs#L142)

### P4A-LIST-002 · Static list defaults expose mutable levels

**Medium · Confirmed ownership gap.** `Levels` returns the backing array. Consumers can cast it and alter shared `PlainBullets` and `PlainNumbers` defaults globally. The constructors already copy input, so protect the published view without changing counter-group identity. [Level storage](../../../src/Broiler.Documents.Model/ListDefinition.cs#L249) · [Published levels](../../../src/Broiler.Documents.Model/ListDefinition.cs#L262) · [Shared defaults](../../../src/Broiler.Documents.Model/ListDefinition.cs#L285)

### P4A-REV-001 · Hiding revisions can repeatedly copy paragraph and document snapshots

**Medium · Confirmed algorithm, costs unmeasured.** `WithoutDeletedRuns` calls the immutable removal operation once per deleted run. `WithoutDeletions` also repeatedly replaces or removes paragraphs and may shift table anchors after each operation. Many small interleaved deletion runs trigger much more copying than one pass over the kept text and formatting. Measure revision-heavy documents, then batch operations while retaining deleted paragraph break and table-boundary behavior. [Document projection](../../../src/Broiler.Documents.Model/TextRevision.cs#L224) · [Run removal](../../../src/Broiler.Documents.Model/TextRevision.cs#L360) · [Paragraph copy](../../../src/Broiler.Documents.Model/RichTextParagraph.cs#L160)

### P4A-IMG-001 · Inline image sizing admits a nonfinite inferred dimension

**Medium · Confirmed by source.** Explicit axes must be positive finite values. One-axis sizing multiplies the given size by the other intrinsic dimension before dividing, then reports success without validating the computed extent. Extreme finite model dimensions can therefore yield nonfinite layout values. Compute the aspect ratio before scaling and explicitly check both results. Keep the existing 96 dpi intrinsic-size convention. [Inference](../../../src/Broiler.Documents.Model/InlineImage.cs#L528) · [Dimension validator](../../../src/Broiler.Documents.Model/InlineImage.cs#L593) · [Pagination consumer](../../../src/Broiler.Documents.Pagination/ImageStore.cs#L45)

## U4 checkpoint · Editor state and history

Reviewed the editor's public entry points, selection movement, keyboard grouping, save points, model delegation and undo/redo stacks. Existing save-point tests exercise grouped typing and saving during later edits. The full `RichTextDocument.cs` audit is still pending.

### P4A-EDIT-001 · A single typing transaction can retain unbounded copying work

**Low · Confirmed algorithm, practical cost unmeasured.** `TypeText` extends the transaction by concatenating its entire previous text payload, while each keystroke also applies a new immutable paragraph and document snapshot. The undo count limit applies to transactions, so it does not cap the work inside an uninterrupted typing group. Measure long programmatic typing and identify whether transaction payload or document copying dominates. Preserve undo grouping and saved-snapshot identity in any change. [Typing continuation](../../../src/Broiler.Documents.Model/RichTextEditor.cs#L188) · [History limit](../../../src/Broiler.Documents.Model/RichTextEditor.cs#L672) · [Save-point tests](../../../src/tests/Broiler.Documents.Model.Tests/RichTextEditorSavePointTests.cs#L231)

## U4 final checkpoint · Document editing and structure

### P4A-MODEL-004 · Multiline insertion loses the split paragraph's rebased page hints

**Medium · Confirmed correctness defect · Source evidence.** [RichTextDocument.cs:365](../../../src/Broiler.Documents.Model/RichTextDocument.cs#L365) splits the original paragraph, then applies a continuation computed from the original style to the tail. [RichTextParagraph.cs:227](../../../src/Broiler.Documents.Model/RichTextParagraph.cs#L227) already partitions and rebases hints for the tail. The multiline insertion overwrites that result and gives inserted intermediate paragraphs the source hint offsets. The explicit split applies the continuation to the tail's own style at [RichTextDocument.cs:386](../../../src/Broiler.Documents.Model/RichTextDocument.cs#L386). Correct the insertion path and cover offsets on both sides of the caret using the existing paragraph break tests.

### P4A-MODEL-005 · Paragraph merge can bypass its out-of-range guard

**Low · Confirmed correctness defect · Source evidence.** [RichTextDocument.cs:394](../../../src/Broiler.Documents.Model/RichTextDocument.cs#L394) adds one to the public index before comparing to the array length, then indexes the array with the original index. An overflow can bypass the guard. Use an overflow-free comparison and preserve the existing no-op and clamped-position behavior for invalid indices.

### P4A-MODEL-006 · Table geometry edits leave paragraph-anchored shapes at old indices

**Medium · Confirmed data-integrity defect · Source evidence.** Row moves reorder the paragraph storage and reconstruct the table at [RichTextDocument.cs:759](../../../src/Broiler.Documents.Model/RichTextDocument.cs#L759). Row and column inserts and deletes, and cell splits, rebuild paragraph storage while passing the old shapes through at [RichTextDocument.cs:907](../../../src/Broiler.Documents.Model/RichTextDocument.cs#L907), [RichTextDocument.cs:988](../../../src/Broiler.Documents.Model/RichTextDocument.cs#L988), [RichTextDocument.cs:1093](../../../src/Broiler.Documents.Model/RichTextDocument.cs#L1093), [RichTextDocument.cs:1187](../../../src/Broiler.Documents.Model/RichTextDocument.cs#L1187), and [RichTextDocument.cs:1294](../../../src/Broiler.Documents.Model/RichTextDocument.cs#L1294). Ordinary edits use `ShiftShapes` at [RichTextDocument.cs:685](../../../src/Broiler.Documents.Model/RichTextDocument.cs#L685). Keep original paragraph identity in the structural edit mapping and define the deleted-anchor outcome using the ordinary edit contract. Measure behavior with paragraph, page, and document anchors.

### P4A-MODEL-007 · Bulk formula publication repeatedly copies the whole document

**Medium · Confirmed complexity issue · Source evidence.** `EvaluateTableFormulas` invokes `ReplaceParagraph` once for every output paragraph at [RichTextDocument.cs:1349](../../../src/Broiler.Documents.Model/RichTextDocument.cs#L1349), then reconstructs the document again at line 1413. `FormatTableCells` does the same at line 1477. Each replacement copies the paragraph collection, giving O(F × P) paragraph-slot work for F replacements in a P-paragraph document. Batch replacements with the same per-cell styles and metadata and measure a formula-heavy table. Check the paragraph snapshot strategy shared with P4A-EDIT-001.

## U7 checkpoint · Cell formatting reviewed

### P4A-FMT-001 · A text format interprets inserted cell values as pattern syntax

**Medium · Confirmed data-integrity defect · Source evidence.** [CellFormatting.cs:596](../../../src/Broiler.Documents.Model/CellFormatting.cs#L596) substitutes the input into the raw fourth section, then `CleanLiteralString` at line 1161 interprets commas, quotes, backslashes, underscores, and asterisks in the result. A normal value like `North, West` in a text-placeholder section loses its comma. `RichTextDocument.FormatTableCells` and CLI table extraction both call this formatter. Interpret pattern syntax before inserting the original cell text and test preservation of punctuation and spaces.

### P4A-FMT-002 · Finite numbers can overflow integer conversion in display formatting

**Medium · Confirmed correctness defect · Source evidence.** [CellFormatting.cs:638](../../../src/Broiler.Documents.Model/CellFormatting.cs#L638) reduces the rounded magnitude to a `long` even though the public input and XLSX formula result are double-based. A finite ordinary value such as 1E20 with integer or fixed-point formatting crosses that conversion's range. The same branch passes the number of decimal placeholders directly to `Math.Round`, whose precision range is 0–15. See the [XLSX reader's cached-result formatting](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Xlsx/XlsxReader.cs#L704) and [existing small-value cases](../../../src/tests/Broiler.Documents.Model.Tests/CellFormattingTests.cs#L135). Use a magnitude-safe formatter and specify supported display precision without changing the saved cell value.

### P4A-FMT-003 · Date and time formatting has divergent token rules

**Medium · Confirmed correctness defect with compatibility questions · Source evidence.** [CellFormatting.cs:1002](../../../src/Broiler.Documents.Model/CellFormatting.cs#L1002) recognizes single and double elapsed-unit brackets when scanning tags, while [CellFormatting.cs:827](../../../src/Broiler.Documents.Model/CellFormatting.cs#L827) only tokenizes the single-letter spellings and [CellFormatting.cs:1205](../../../src/Broiler.Documents.Model/CellFormatting.cs#L1205) removes bracket contents before date/time classification. The current elapsed test covers `[h]:mm:ss` with additional time tokens at [CellFormattingTests.cs:245](../../../src/tests/Broiler.Documents.Model.Tests/CellFormattingTests.cs#L245). Align classification and tokenization for the syntax Core already recognizes. Compare against FormatCodes and decide broader format policy separately.

## U7 checkpoint · Table grid reviewed

### P4A-TABLE-003 · The sparse grid expands every covered cell position

**High · Confirmed resource-bound defect · Source evidence.** [TableGrid.cs:924](../../../src/Broiler.Documents.Model/TableGrid.cs#L924) creates a dictionary entry and object for each occupied position of every merged rectangle. The 250,000 guard at line 957 only applies to the additional flat array. The formula entry point calls this builder at [TableFormulaEngine.cs:1089](../../../src/Broiler.Documents.Model/TableFormulaEngine.cs#L1089) and CLI table extraction calls it at [TableExtraction.cs:311](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Cli/Documents/TableExtraction.cs#L311). Account for covered area before expansion or use bounded range storage. Preserve ordinary continuation lookup and coordinate ordering. Track jointly with P4A-TABLE-002.

### P4A-TABLE-004 · Grid transformations drop cell metadata

**Medium · Confirmed data-integrity defect · Source evidence.** `SubGrid`, the three transforms, and row/column edits construct replacement cells with geometry, borders, and padding only, for example [TableGrid.cs:463](../../../src/Broiler.Documents.Model/TableGrid.cs#L463) and [TableGrid.cs:508](../../../src/Broiler.Documents.Model/TableGrid.cs#L508). The constructor and init properties at [DocumentTable.cs:1812](../../../src/Broiler.Documents.Model/DocumentTable.cs#L1812) carry formula, number format, cached value, wrap, note, and hyperlink. `ToTable` returns the transformed entries at [TableGrid.cs:820](../../../src/Broiler.Documents.Model/TableGrid.cs#L820). Preserve payload during geometry changes. Resolve reference rebasing in formulas as a separate compatibility decision.

### P4A-TABLE-005 · Empty positions are allocated and scanned across the entire requested extent

**Medium · Confirmed complexity issue · Source evidence.** [TableGrid.cs:417](../../../src/Broiler.Documents.Model/TableGrid.cs#L417) enumerates the whole subgrid rectangle and allocates an empty slot for misses through line 182. [TableGrid.cs:816](../../../src/Broiler.Documents.Model/TableGrid.cs#L816) scans every entry again per row during `ToTable`. Clip and match stored ranges for extraction and group roots once for materialization. Preserve deterministic order and benchmark sparse and dense cases independently.

## U7 checkpoint · Structural table editing reviewed

### P4A-TABLE-006 · Partial-width multirow merges reassign unrelated cell text

**High · Confirmed data-integrity defect · Source evidence.** [DocumentTable.cs:1259](../../../src/Broiler.Documents.Model/DocumentTable.cs#L1259) totals selected cell paragraphs and [DocumentTable.cs:1354](../../../src/Broiler.Documents.Model/DocumentTable.cs#L1354) reassigns contiguous ranges in row-major order. [RichTextDocument.cs:1200](../../../src/Broiler.Documents.Model/RichTextDocument.cs#L1200) replaces only the table and keeps the original paragraph order. For a 2×3 table containing A, B, C and D, E, F, a top-left 2×2 merge gives the root A, B, C, D even though the selected cells contain A, B, D, E. The unaffected first-row third cell receives E. Reorder paragraphs from an explicit source map and keep nested tables, shapes, and sections attached to their content. This shares the edit mapping with P4A-MODEL-006.

### P4A-TABLE-007 · Column and split edits infer text sources from destination indices

**High · Confirmed data-integrity defect · Source evidence.** [RichTextDocument.cs:1022](../../../src/Broiler.Documents.Model/RichTextDocument.cs#L1022) uses the presence of the old cell at the new column to decide whether to create content. In an ordinary row A, B, inserting between them skips the paragraph factory and copies B into both the inserted cell and the shifted original. `SplitTableCell` indexes the old paragraphs with the newly rebased index at [RichTextDocument.cs:1239](../../../src/Broiler.Documents.Model/RichTextDocument.cs#L1239), confusing added paragraphs with following source content. Deleting the sole column calls `DeleteTableRow(table, 0)` at line 1109, leaving a table when it had multiple rows. Carry original cell identity and explicit inserted/deleted spans through each edit. Validate text, paragraph counts, and neighboring structures.

### P4A-TABLE-008 · Row removal copies a continuing root after removing its content

**Medium · Confirmed data-integrity defect · Source evidence.** [DocumentTable.cs:916](../../../src/Broiler.Documents.Model/DocumentTable.cs#L916) promotes a vertical continuation using the removed root's paragraph index and count. The table count at line 944 subtracts the entire removed row, and [RichTextDocument.cs:939](../../../src/Broiler.Documents.Model/RichTextDocument.cs#L939) removes that paragraph interval. The promoted root can then read following content or fail `ValidateParagraphInvariants`. Define whether continued cells retain their content and apply that policy to both metadata and paragraph movement.

### P4A-TABLE-009 · Ordinary table replacements reset independent sheet metadata

**Medium · Confirmed data-integrity defect · Source evidence.** [DocumentTable.cs:351](../../../src/Broiler.Documents.Model/DocumentTable.cs#L351) rebuilds the table without its gridline, pane, filter, validation, conditional-format, or column properties. Row edits also construct rows without hidden, outline, and collapse state at line 710. Formula publication in [RichTextDocument.cs:1372](../../../src/Broiler.Documents.Model/RichTextDocument.cs#L1372) and line 1381 uses the same incomplete reconstruction. The existing `WithName` method explicitly preserves the table properties at line 195. Preserve independent metadata and decide how coordinate-bearing settings should migrate during geometry changes.

### P4A-TABLE-010 · First concurrent table lookup can duplicate the full grid construction

**Low · Confirmed repeated-work risk · Source evidence.** [DocumentTable.cs:1703](../../../src/Broiler.Documents.Model/DocumentTable.cs#L1703) sets a lazy field with an unsynchronized read and assignment. Independent readers can build the full grid simultaneously. No data corruption was established. Resolve immutable publication and grid limits in P4A-MODEL-001 and P4A-TABLE-003 before choosing cache synchronization.

## U7 final checkpoint · Formula parsing, dependencies, and evaluation

### P4A-FORM-001 · Formula parsing and dependency traversal have no shared work budget

**High · Confirmed resource-bound defect · Source evidence.** The parser recurses through operands and parenthesized expressions at [TableFormulaEngine.cs:748](../../../src/Broiler.Documents.Model/TableFormulaEngine.cs#L748) and line 770. AST traversal recurses at line 1354 and follows cell dependencies recursively at line 1201. Local ranges are expanded into a dependency set and again into argument values at lines 1344 and 2552. `RichTextDocument.EvaluateTableFormulas` and CLI formula inspection expose these paths to document content. Establish parser depth, graph work, and reference expansion boundaries before allocation. Prefer bounded traversal and report a formula-level diagnostic under the chosen policy.

### P4A-FORM-002 · Cross-sheet ranges silently drop valid references

**High · Confirmed data-integrity defect · Source evidence.** [TableFormulaEngine.cs:1459](../../../src/Broiler.Documents.Model/TableFormulaEngine.cs#L1459) and line 2463 cap zero-based cross-sheet coordinates at 1000 and 256 independently of the table or callback. A valid range of values spanning the boundary can yield a plausible subtotal with cells omitted. The fallback resolver rebuilds the target grid per address at line 1267. Separate dimension resolution from work limits and surface a diagnostic when a range cannot be evaluated fully. Share grid lookup for a single evaluation.

### P4A-FORM-003 · Range consumers disagree on the coordinates in scope

**Medium · Confirmed correctness defect · Source evidence.** [TableFormulaEngine.cs:362](../../../src/Broiler.Documents.Model/TableFormulaEngine.cs#L362) clamps both bounds independently, snapping a wholly out-of-range reference onto the last valid row or column. The dimensions path at line 2452 instead produces a zero-length range. `SUM` and `INDEX` can therefore use different cells for the same source range. A scalar directional reference also uses the default A1 address when its enumeration is empty at line 1497. Share a bounded range intersection and choose an explicit empty-range result for scalar consumers.

### P4A-FORM-004 · Formula diagnostics classify dependents as cycle members

**Medium · Confirmed diagnostic defect · Source evidence.** The DFS marks the actual cycle at [TableFormulaEngine.cs:1216](../../../src/Broiler.Documents.Model/TableFormulaEngine.cs#L1216), then adds every formula on a path to a cyclic dependency at line 1228. [TableIntrospection.cs:527](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Cli/Documents/TableIntrospection.cs#L527) treats `CyclicCells` as membership. Preserve actual cycle membership separately from propagated evaluation errors. Decide how inactive branches in conditional formulas affect dependencies before changing their semantics.

### P4A-FORM-005 · Parser accepts unclosed literal delimiters and truncates row-range endpoints

**Medium · Confirmed validation defect · Source evidence.** [TableFormulaEngine.cs:566](../../../src/Broiler.Documents.Model/TableFormulaEngine.cs#L566) emits a string token after end of input even when a closing delimiter was absent. The quoted identifier path at line 596 does the same. Line 809 converts numeric row-range endpoints to integers without verifying integrality. The public address helper also casts within a checked arithmetic expression at line 277 and can throw from a `Try` API. Validate token termination and endpoint bounds while preserving escaped delimiters and supported reference forms.

### P4A-FORM-006 · Number text can escape a formula-level error boundary

**Medium · Confirmed exception-safety defect · Source evidence.** [TableFormulaEngine.cs:100](../../../src/Broiler.Documents.Model/TableFormulaEngine.cs#L100) excludes non-finite numeric values, but numeric coercion from a text cell at line 136 accepts any successful double conversion. `SIGN` then invokes `Math.Sign` at line 1848, which throws for NaN. `Evaluate` publishes cell errors as values at line 1291 and has no evaluation guard translating that exception. Validate finite values at the coercion boundary and keep unsupported numbers inside formula error reporting.

### P4A-FORM-007 · Sparse initial values can be reported but read as empty by formulas

**Medium · Confirmed correctness defect · Source evidence.** [TableFormulaEngine.cs:1166](../../../src/Broiler.Documents.Model/TableFormulaEngine.cs#L1166) adds caller-supplied values that have no declared grid root. Formula lookup returns empty for an unoccupied slot before consulting that dictionary at line 1436. The final result therefore shows a value that a formula reading the same in-bounds coordinate did not observe. Align formula lookup with result construction and explicitly cover merged continuations.

## U8 checkpoint · Main layout loop and table composition reviewed through line 3970

### P4A-LAYOUT-006 · Floating-table clipping drops all subsequent rows

**High · Confirmed data-integrity defect · Source evidence.** The partially fitting first-row branch at [DocumentLayout.cs:994](../../../src/Broiler.Documents.Pagination/DocumentLayout.cs#L994) places a clipped row and breaks the loop without enqueuing any later rows. The caller advances past the entire table at line 1447. Other pagination branches enqueue the remaining rows at line 958 or 984. Preserve the continuation after clipping and verify behavior with a long row followed by independently identifiable rows.

### P4A-LAYOUT-007 · Notes cited only inside hidden sections can appear in the rendered document

**High · Confirmed visibility defect · Source evidence.** [DocumentLayout.cs:332](../../../src/Broiler.Documents.Pagination/DocumentLayout.cs#L332) excludes hidden paragraphs from label calculation, and the body loop skips them at line 1397. Trailing notes are collected from all paragraphs at line 2170 and rendered at line 2207. In paged mode this affects endnotes, and continuous mode also gathers footnotes. Apply the same visible-citation rule for all note placement and test shared notes with both hidden and visible citations.

### P4A-LAYOUT-008 · Body page numbers are computed before page placement

**Medium · Confirmed correctness defect · Source evidence.** [DocumentLayout.cs:1680](../../../src/Broiler.Documents.Pagination/DocumentLayout.cs#L1680) substitutes page-number fields before column, parity, keep, and ordinary overflow decisions at lines 1704, 1737, 1900, and 2084. Recomposition after moving uses the already substituted paragraph. An ordinary body paragraph pushed to the next page can display the previous page number. Resolve from the assigned physical and logical page and define the contract for fields in a paragraph spanning pages.

### P4A-LAYOUT-009 · Table layout sizes working arrays from the greatest logical column

**High · Confirmed resource-bound defect · Source evidence.** [DocumentLayout.cs:3295](../../../src/Broiler.Documents.Pagination/DocumentLayout.cs#L3295) and line 3441 allocate arrays from `ColumnCount`, which uses public cell coordinates and spans at line 3469. `ComposeTable` also follows nested tables through `ComposeBlocks` at line 3551 without the depth guard used by the auto-fit measurement at line 3330. Validate layout topology and nesting before composition. Keep budgets shared with P4A-TABLE-002 and P4A-TABLE-003 and independent of the selected output format.

### P4A-LAYOUT-010 · Pagination repeatedly scans document-wide table and shape collections

**Medium · Confirmed complexity issue · Source evidence.** The main paragraph loop calls linear `DocumentTable.StartingAt` at [DocumentLayout.cs:1395](../../../src/Broiler.Documents.Pagination/DocumentLayout.cs#L1395) and scans all shapes at line 1784. Cell paragraph composition repeats document-wide shape scans at lines 3660 and 3705. Placement scans all shapes again per page at line 2787. Index stable anchors for each layout call and preserve source order and first-match table semantics. Benchmark sparse anchors on long documents before restructuring the compositor.

## U8 final checkpoint · Row continuations, linked frames, fields, and line placement

Read through line 6520 of `DocumentLayout.cs`, including row paint, fitted and remainder construction, shape flow, running bands, note composition, line metrics, tokenization, and column balancing. Traced the result through `DocumentPaginator`, `DocumentPagePainter`, the CLI render pipeline, and the pagination and CLI layout suites. The XML remarks on the type still describe its predecessor and predate split footnotes and shared pagination. Update those descriptions alongside focused fixes.

### P4A-LAYOUT-011 · Continuous page reconstruction drops floating-table paint order

**Medium · Confirmed rendering defect · Source evidence.** [DocumentLayout.cs:2314](../../../src/Broiler.Documents.Pagination/DocumentLayout.cs#L2314) replaces the page and carries its combined lines, shapes, and cells, but leaves behind the floating-table and inline-only collections set at line 2413. [DocumentPagePainter.cs:132](../../../src/Broiler.Documents.Pagination/DocumentPagePainter.cs#L132) then takes the ordinary paint path and loses the layer and z-order data used for floating tables. Preserve page paint metadata when setting the continuous page height. Check height against the bounds of content that paints independently of the final body baseline.

### P4A-LAYOUT-012 · Pending footnote geometry is reused across different page widths

**Medium · Confirmed geometry risk under mixed page setups · Source evidence.** [DocumentLayout.cs:5110](../../../src/Broiler.Documents.Pagination/DocumentLayout.cs#L5110) caches the composed `NoteBlock` by note identity although composition uses the current page box width and left origin. [DocumentLayout.cs:684](../../../src/Broiler.Documents.Pagination/DocumentLayout.cs#L684) uses that cache for carried parts after [DocumentLayout.cs:817](../../../src/Broiler.Documents.Pagination/DocumentLayout.cs#L817) installs the next page geometry. Width-changing sections or page-style sequences can therefore retain old line breaks or horizontal positions. Define whether carried notes retain originating width or reflow and preserve the source position of any continuation.

### P4A-LAYOUT-013 · Shared layout instance has mutable invocation state

**Low · Potential concurrency risk · Source evidence.** [DocumentLayout.cs:215](../../../src/Broiler.Documents.Pagination/DocumentLayout.cs#L215) resets and mutates fields held by the public instance. A concurrent or reentrant invocation can share page, grid, note, and list state. The [standard paginator](../../../src/Broiler.Documents.Pagination/DocumentPaginator.cs#L91) creates a fresh instance, and the [CLI render pipeline](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Cli/Rendering/RenderPipeline.cs#L228) does likewise. Clarify the instance contract first. Keep future state extraction tied to a verified caller need or an isolated composition change.

## Review checkpoint

| Work unit | Reviewed | Scope |
|---|---:|---:|
| U1 | 26 | 26 |
| U2 | 9 | 9 |
| U3 | 10 | 10 |
| U4 | 28 | 28 |
| U5 | 23 | 23 |
| U6 | 17 | 17 |
| U7 | 18 | 18 |
| U8 | 9 | 9 |
| U9 | 10 | 10 |

The [file inventory](phase4a-file-inventory.md) reconciles all four runtime projects with this checkpoint. The final counts are 35 Documents, 10 FormatCodes, 86 Model, and 19 Pagination files. No production source, repository tests, or golden baselines were modified for Phase 4A.

## Validation details

| Release suite | Passed | Failed | Skipped |
|---|---:|---:|---:|
| Documents | 177 | 0 | 0 |
| FormatCodes | 49 | 0 | 0 |
| Model | 424 | 0 | 0 |
| Pagination | 554 | 0 | 0 |
| **Total** | **1,204** | **0** | **0** |

Three benign checks ran through a scratch Release harness under the ignored `test-results/phase4a/observations` directory. They used current project references and left the repository's tests intact.

| Finding | Ordinary input | Observed | Expected |
|---|---|---|---|
| P4A-TABLE-006 | Merge the top-left 2×2 cells in rows A B C and D E F | Root A B C D, unchanged-position neighbor E | Root A B D E, unchanged-position neighbor C |
| P4A-TABLE-007 | Insert a column at index 1 using a factory that returns New | A B B C and D E E F | A New B C and D New E F |
| P4A-FMT-001 | Format North, West through a text-placeholder section | North West | North, West |

The Windows Release result matches the historical Core test count. Cached package dependencies supported the builds. The NuGet advisory endpoint was unreachable in this environment, so the build and smoke commands disabled the NuGet audit for verification. NativeAOT publish and native execution remain open because of the recorded MSBuild host error. Linux runtime behavior, Codecs integration, corpus roundtrips, and allocation measurements remain unverified in Phase 4A.
