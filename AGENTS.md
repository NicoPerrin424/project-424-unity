# Unity project agent instructions

Always work directly on `master` in the main checkout. Never create Git worktrees or additional checkouts for editing or releasing. Coordinate concurrent work in the main checkout and preserve unrelated changes; if safe progress is blocked, stop and explain the blocker instead of creating an isolated checkout.

Keep only the main `project-424-unity` checkout in Unity Hub. For every temporary test, diagnostic, preview or build project, launch the Editor directly with `-forgetProjectPath`, including retries and interactive launches. Never register disposable copies in Hub or launch them with `-useHub`/`-hubIPC`. Follow the [temporary-project workflow](README.md#temporary-test-and-build-projects). Preserve other tasks' running Editors and unfinished work.

Run automated Unity tests muted. Use `-noaudio` and mute the disposable test project before launching; preserve the main project and system audio settings. For audio/performance investigations, retain audio processing and mute output instead.

For Drive 424 releases, follow [client-web’s release authorization](https://github.com/PERRINN/client-web/blob/master/AGENTS.md#releases), including its standing approval of the existing Mac direct-distribution method. An authorized release does not need another owner approval for that unchanged method or its required `--allow-unnotarized` publisher flag.
