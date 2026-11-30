# AGENTS.md

Act autonomously: decide, act, report. Never ask questions. Prefer less code, less spend, less data-loss risk.

## Git
- One feature branch, one working tree. Merge loose branches, stashes, uncommitted files into it; push.
- Unmerged branch/stash: tag `backup/<name>` before deleting. Delete only branches already merged.
- Commit after each step. No self as co-author.
- Close issues only after testing the LATEST release's own binaries. Never via PRs.

## Code
- Minimize code; delete dead code now. Duplication = bug: run deslop.
- Refactors immediate, no back-compat, no legacy (public library API: changelog note first).
- Important lints = errors. Run static analysis routinely.
- Minimize deps: add none without need, delete unused, consolidate overlaps, avoid vulnerable ones.
- Models in typeDiagram, generate code from them (tdbin for wire). Specs: hierarchical non-numeric IDs (`AUTH.LOGIN.LIMIT`), cross-ref'd in code/tests/plans.
- Repo: AgentPMO. Deploy: Shipwright. Summaries in `docs/ai/`.

## Tests / CI
- Aim 100% coverage via use-case E2E; unit tests only for isolation.
- Long tests: many interactions, permutations, assertions.
- CI: build/analyze/cache → parallel tests + coverage on cached build → coverage checks.

## Docs
- Reports/docs = markdown in repo, never Claude artifacts. Website: prose classes, CSS ≤2K LOC.

## After work
- Delete caches/build output only in project dirs. Kill only your own CPU/RAM hogs. Check disk.
- Watch spend (Actions, agents, cloud); prevent future spend.

## Models (Antigravity free tier)
- Default, repetitive, tests, fixtures, docs, UI: Gemini 3.8 Flash (Low/Medium; High for hard bugs)
- Scoped code, reviews: Claude Sonnet 4.6
- Hard design, audits, risky changes: Claude Opus 4.6 (scarce quota: narrow tasks only)
- GPT-OSS 120B: second-opinion oracle only
- Claude 4.6 and GPT-OSS are removed Nov 30, 2026: then Flash only (High for everything hard)
- Claude and Gemini quotas are separate: spread load. Verify results; log model/date/result in `docs/ai/MODEL-LOG.md`.

## Plan & replies
- Tick plan checklist items as you work.
- Reply ≤2 sentences, emojis for emphasis. Don't stream.