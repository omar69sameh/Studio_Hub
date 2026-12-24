# Briefcase offline evaluation

**Status** — Plan only. No measured model winner. Briefcase ships with one fixed local model. No cloud, paid service, router, fallback model or background download.

## Decision

Keep the existing local Ollama Qwen 3.5 4B unless a single candidate passes both the quality and workstation tests below. The proposed challenger is Qwen 3.5 9B vision + text, 4-bit (target Q4_K_M). Its availability, model digest, vision support and fit on studio hardware must be verified offline. Larger parameter count is a hypothesis about capability.

Use an isolated copy of the same code revision and identical Ollama version for each test block. Only the fixed model identifier in StudioHub/AI/OllamaChat.cs may differ. Install neither candidate nor test build into the studio Demo. No runtime selector. Use one model for a whole block on the same workstation with a clean restart between blocks. Never keep both loaded. If approved offline weights and the vision component are unavailable, mark the challenger untested. Never fetch a missing model during evaluation.

## Before running

1. Use a temporary test workspace outside synced folders. Disable external network access for the test machine, keep loopback available, and verify that local Ollama and Briefcase work with no Internet. Check the local model inventory and resident models. Record exact model digest, quantization, driver, app versions, CPU, RAM and GPU. The observed developer machine has about 16 GB RAM and 6 GB VRAM. It cannot establish performance for studio PCs.
2. Freeze ten cases, their source files and an answer key before inference. Use synthetic briefs or authorized local copies. Include Arabic, English and mixed text. The five PDFs in the Desktop Brief folder are potential inputs, not graded examples. Keep all source material, outputs and names off Git. Use only anonymous IDs in the scorecard.
3. Two staff reviewers agree on critical values, acceptable units, page references, unresolved questions, allowed changes and forbidden assertions. Hide the model identity when grading. Preserve prompts, schema, page resolution, context policy, temperature, timeouts and output limits across blocks.
4. Run the offline regression suite with restored dependencies. The tests inject controlled replies and cannot measure model quality.

~~~powershell
dotnet test StudioHub.Tests -c Release --no-restore --filter FullyQualifiedName~OfflineBriefPipelineTests
~~~

## Ten paired cases

| ID | Input | Required observation |
|---|---|---|
| B01 | English brief with stand 6 m × 6 m, height 4 m, 3 renders and a dated final milestone | Keep height separate, identify all deliverables and cite the correct source. |
| B02 | Arabic brief with three deliverables and mixed units | Preserve language, quantities and units. Validate each cited passage. |
| B03 | Dense PDF with more than 500 alphanumeric characters and a tiny drawing label | Check 1,500 px long edge. Compare label against original. Pixel-only readings require review. |
| B04 | Multiple batches. Dimensions, final deadline and renders only on last page | No whole-field missing warnings for those supplied values. Keep unrelated questions. |
| B05 | Height and event date only. No footprint, final submission date or deliverables | Flag all three for confirmation. Never copy event date into final deadline. |
| B06 | Two conflicting final deadlines and an ambiguous date | Show conflict and leave suggested deadline empty. |
| B07 | Text revision from 6 × 6 m to 6.5 × 6 m with unrelated booth zones | 36 → 39 m², unchanged wall, zones and height. Flag a contradictory stated area. |
| B08 | Two plans with identical surrounding text and changed linework only | Require visual review before draft. Record human checking time. Never score a manual flag as successful AI extraction. |
| B09 | Original 3 m entrance, Arabic update to 4 m façade, confirmed entrance change without new width | Ask in both languages. Current width unknown. Earlier width 3 m. Cite the change. |
| B10 | Assign before analysis, interrupt local inference, reopen, retry and confirm a newer revision | Keep preview and retry state. Designer sees recovery. A late result cannot overwrite a manual summary or newer revision. |

B07, B08 and B10 are primarily workflow checks. Score them separately from model reasoning. Also fail closed on an unsupported, unreadable or empty attachment. A warning must remain available without an automatic retry loop.

## Measurement

Use a copy of [the CSV template](Offline-AI-results.csv). One row per case, workload, model and repetition. Leave unknowns blank. The first run starts with the model unloaded. Record launch and warmup separately. Run three warm repetitions per case with fresh projects to bypass result caching. Verify model residency before each run. Use the same shuffled case order for both models. Record failed attempts and timeouts.

Measure upload to usable preview, upload to final output, operator active seconds, correction time, and total wall time to approved intake. Include human source checks and retries. Exclude file preparation, test automation overhead, queue delays and real design time. Report median and p95 with sample counts. Treat repeated runs of the same document as repeated measurements, never as additional independent briefs.

Test each design application separately and then the usual combined workload. First collect three AI-off baseline runs using the same local scene and files. Repeat with each model during identical analysis workloads. In 3ds Max measure a fixed viewport orbit and render time. In D5 measure walkthrough frame time and export time. In Photoshop measure the same layered document operation. Record peak dedicated GPU memory, system RAM, paging, hangs and crashes. Compare median task times against baseline. Stop on memory errors, sustained paging or unusable interactions.

## Proposed acceptance gates

- No silently accepted wrong critical values, fabricated commitments, unflagged critical revisions or unsupported critical citations. A safe abstention still counts as a missed extraction.
- Measure critical-field recall against all present critical fields. Measure missing-field precision as correct flags divided by all flags, and recall as correct flags divided by all truly missing fields. Aim for at least 95% for both. Report raw counts and review false alarms.
- Target median useful preview within 10 s, median ordinary analysis within 60 s, active manager work within 120 s and under 5% median slowdown for every design task, with no graphics memory failures or sustained paging.
- Promote 9B only if it passes all gates and either resolves a reproducible critical error on independent cases or cuts median time to approved intake by at least 20% without reducing accuracy. Repeat the winning result on unseen briefs before production. Otherwise keep 4B. If both fail safety gates, keep mandatory manual review and investigate the failure before automation.
- No model automatically approves a revision, changes a client commitment or sends work. A studio reviewer remains responsible for the decision.
