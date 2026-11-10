# Unity project agent instructions

Keep only the main `project-424-unity` checkout in Unity Hub. For every temporary test, diagnostic, preview or build project, launch the Editor directly with `-forgetProjectPath`, including retries and interactive launches. Never register disposable copies in Hub or launch them with `-useHub`/`-hubIPC`. Follow the [temporary-project workflow](README.md#temporary-test-and-build-projects). Preserve other tasks' running Editors and unfinished work.
