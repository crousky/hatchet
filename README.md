# Hatchet

**A local software factory.** Give it an architecture spec and a Git repository. A locally hosted model plans the work, writes it, tests it, reviews it and commits it, one subtask at a time. Anything it can't finish comes back to you.

Hatchet is for people who want to put a local model (it's built around Qwen 3.8, served by LM Studio or Ollama) to work on real repositories, with the checks that make that safe: a clean working tree, a separate branch, your own build and test command as the gate, and a human at every decision that matters.

> **Status:** an early, personal project that is now public. It works and has an automated test suite, but expect rough edges. It is developed and used on Windows. The code has Linux and macOS paths, but they haven't had much use, so reports are welcome. Please read [Safety](#safety) before pointing it at a repository.

## What you get

- **A planner you can overrule.** Hatchet splits your spec into ordered subtasks and shows you the plan. Approve, edit or reorder it before anything is built.
- **Your tests are the judge.** Every subtask must pass your build and test command before a reviewer sees it. Failures go to a fixer, with a budget.
- **One commit per subtask**, on a `factory/run-N` branch. Nothing merges until you click Merge, and nothing is pushed until you click Open PR.
- **You see what it used.** Tokens are counted apart for the local model and Claude, for the run and for each subtask, with Claude Code's own cost figure. An optional token ceiling pauses a subtask that keeps spending.
- **Stuck work comes back to you.** When a subtask runs out of attempts, or the model server goes away, the run pauses and asks. You can give guidance, fix it by hand and re-verify, skip it, or cancel.
- **Claude as a backup, or as the whole crew.** Any agent can run on Claude through the Claude Code CLI, which uses your Claude login, not an API key. By default, fixes the local model can't land escalate to Claude.
- **Built for small-model failure modes.** It catches runaway repetition, trims prompts that don't fit the context window, feeds agents real type signatures from your repo, its NuGet packages and the .NET shared framework, and the parameters of your Razor components, and keeps fixes from routing around the spec. See [how it works](docs/how-it-works.md).
- **Drivable from Claude Code.** Hatchet is also an MCP server, so you can plan a change with Claude and have your local model build it. See [docs/mcp.md](docs/mcp.md).

## Quick start

You need:

- The [.NET SDK](https://dotnet.microsoft.com/download) (9 or 10) and Git. The web app carries its own ASP.NET Core 9 runtime, so nothing else needs installing.
- A model served over an OpenAI-compatible API. See step 1 below.
- **Optional:** the [Claude Code](https://claude.com/claude-code) CLI, if you want any agent to run on Claude.
- **Optional:** the Antigravity CLI (`agy`), if you want any agent to run on Gemini.

1. **Serve the model.**
   - **LM Studio:** load Qwen 3.8 and start the local server (`http://localhost:1234/v1`).
   - **Ollama:** run the model (`http://localhost:11434/v1`). Set `OLLAMA_CONTEXT_LENGTH=32768` or higher, because a small default silently truncates long prompts.
2. **Get and start Hatchet.**

   ```bash
   git clone https://github.com/crousky/hatchet.git
   cd hatchet
   dotnet run --project src/Factory.Web
   ```

   Then open http://localhost:5199. On Windows, `./run.ps1` does the same and opens your browser for you, or install the [tray app](#start-at-sign-in-with-the-tray-app) to have Hatchet start when you sign in.
3. **Connect the model.** In **Settings**, pick your server and press **Test**. Choose the model ID your server actually reports. The default is `qwen3.8`, and servers often name it differently.
4. **Start a run.** In **New run**, paste or upload your spec, point at a clean Git repository, and set the verification command, or leave it on automatic detection. Add extra checks for files your build doesn't cover, such as `az bicep build` for `infra/**`.

New to this? Try a small, throwaway repository first, so you can watch a whole run before trusting it with anything you care about.

### Start at sign-in with the tray app

On Windows, a tray app can keep Hatchet running for you:

```powershell
./install-tray.ps1
```

This installs the tray in `%LOCALAPPDATA%\Hatchet\tray` and starts it. From then on it starts each time you sign in to Windows, and it starts Hatchet from your clone. Its icon shows whether Hatchet is running (green), starting or stopping (amber), stopped (grey) or failed (red). Click the icon to open Hatchet. Right-click it for:

- **Start, Stop and Restart.** Hatchet runs from source, so each start rebuilds it, and Restart picks up code you've just pulled. A stop shuts Hatchet down cleanly, pausing any runs in flight as a normal shutdown does.
- **Open log.** Hatchet's output goes to `logs\hatchet.log` in its data folder. Each start keeps the last log as `hatchet.previous.log`.
- **Start at login**, to turn starting at sign-in off or on again.
- **Exit**, which stops Hatchet too.

The tray runs Hatchet in Release, so `dotnet build` and `dotnet test` still work while it runs. If Hatchet is already running when the tray starts, such as from `run.ps1`, the tray leaves it alone. Run `./install-tray.ps1` again to update the tray after pulling, and `./install-tray.ps1 -Uninstall` to remove it.

### What makes a good spec

Hatchet works from an architecture spec: a markdown document describing the structure, stack and behaviour you want. The more exact it is, the better the plan. Hatchet's own [original design spec](docs/original-design-spec.md) is an example of the kind of document it was built from.

## How a run works

| Stage | Agent | Effort | Temp | What happens |
| :--- | :--- | :--- | :--- | :--- |
| Ingest | | | | Scans the repo into a lightweight map. |
| Decompose | Task Planner | `xhigh` | 0.6 | Splits the spec into ordered subtasks. You can approve, edit or reorder them. |
| Refine | Context Specifier | `medium` | 0.4 | Reads the relevant files and writes exact signatures, test cases and edge cases. |
| Build | Code Generator | `medium` | 0.2 | Writes the code and tests on a `factory/run-N` branch. |
| Verify | | | | Runs your command. A failure goes to the Fixer, and the Reviewer doesn't run until it passes. |
| Review | Static Reviewer | `xhigh` | 0.3 | Checks the diff against the refined spec. Approval commits as `feat(subtask): ...`. |
| Fix | Bug Fixer | `xhigh` | 0.2 | Runs only after a failed Verify or a rejected Review. Gets 3 attempts before the first review, and 3 more after it. |
| Integrate | | | | Runs the full check once more, then offers one-click merge, one-click pull request, or a PR draft to send yourself. If it fails, the Bug Fixer gets the errors as one more subtask, "Make the final check pass", which is reviewed and committed as `fix(integrate): ...`. |

Roles differ by system prompt, JSON schema, temperature and `reasoning_effort`, all of which can be changed in Settings:

![The agent profiles table in Settings, showing each role's stage, model, reasoning effort and temperature](docs/images/agent-profiles.png)

Each role runs on the local model by default, or on Claude through the Claude Code CLI. When a fix fails on the local model, the next attempt goes to Claude, and so does a local fix still running after 90 minutes. While any agent is working, you can stop its call and hand it to another model from its card in the agent pane.

A run can also bring its own choice, picked under **Model** on the New run page or as `model` in `start_run`:

- **A run profile** (`profile:<name>`) gives each agent its own model. Hatchet starts with three, and you can edit them or add your own in Settings: `local` builds on the local model with Claude planning and reviewing, `strong` builds on Claude Sonnet with Claude Opus planning, reviewing and making the last fix attempt, and `all-opus` puts every agent on Claude Opus.
- **One model** (`local:<model id>`, `claude:opus`, `claude:sonnet` or `claude:haiku`) puts every agent on it.

One subtask can also be marked **strong**, in the plan editor or with `tier` in a plan handed over through MCP. Its Context Specifier, Code Generator and Bug Fixer then run on the `strong` profile's models while the rest of the run stays where it was, so a mostly local run can send its one long, hard step to Claude.

The run keeps its choice when it is paused, resumed or Hatchet restarts, and other runs keep theirs, so a run that needs Claude throughout and one built locally can be open at once without changing Settings in between. The run page shows the choice.

Once three subtasks are done, the run header shows a likely range for the working time left. It's based on how long the finished subtasks took, and time paused doesn't count. It narrows as more subtasks finish.

Retries are automatic. Before it asks you, Hatchet makes one last fix on Claude Opus once the normal attempts are used (unless the Bug Fixer is already on Opus, or Claude fixes are switched off). It also stops early when two fixes in a row end in the same error, because that usually means the cause is outside the code, such as a missing download. Fixes the spec guard refuses don't use up attempts, though a run of them still stops the subtask.

If a subtask runs out of attempts, or the model server goes away, the run pauses and asks you what to do. While it is paused you can also change the steps that haven't started, on the Plan tab. You can retry with your own guidance, re-verify after fixing it by hand, restart the subtask, skip it, or cancel the run. Your guidance goes to every agent that works on the subtask from then on. Runs interrupted by a restart pause the same way and can be resumed.

## Ad hoc requests

Beside a repository's runs, you can ask Hatchet for one-off things. They're grouped under that repository on the Runs page, each with its own page showing live output, and you can stop, repeat or delete them.

- **Status report:** the branch, uncommitted changes, every run's progress, what each is doing now and what needs you. Built from Hatchet's own data, so it's instant and needs no model.
- **Run the app:** starts the latest commit, using the command Hatchet detects (dotnet, npm, cargo, go or python) or one you give. It keeps running until you stop it.
- **Run command:** the same, for any command, such as the tests.
- **Ask:** a free-form question, answered by Claude Code. It gets the status report and can read and search the repository's files, and nothing else.
- **Report a defect or change:** describe what's wrong, or what you want, and attach screenshots by pasting (`Ctrl+V`), dropping or choosing them. Claude Code reads the screenshots and the code, read-only, and writes up what it found. Hatchet then starts a run from that, which waits for you to approve its plan. You can pick the model for the whole run, any local model your server has or Claude Opus, Sonnet or Haiku, or leave it to Settings. If Claude finds nothing in the project to change, such as a bad install, it starts no run and tells you what to do instead.

Commands run in an isolated copy of the repository's latest commit (a git worktree under Hatchet's data folder), so they never disturb a run that is building in the same folder. The catch is that uncommitted work isn't in the copy. Only one command runs per repository at a time. The same requests are available to Claude Code over MCP; see [Claude Code and MCP](docs/mcp.md).

## Documentation

| Page | What's in it |
| :--- | :--- |
| [How it works](docs/how-it-works.md) | Keeping fixes to the spec, type definitions in prompts, runaway-answer handling, projects and the run queue |
| [Skills](docs/skills.md) | Write instructions once, and have the planner hand them to the agents that need them |
| [Claude Code and MCP](docs/mcp.md) | Plan with Claude, build with your local model |
| [Original design spec](docs/original-design-spec.md) | The spec Hatchet was first built from, kept for context |
| [Contributing](CONTRIBUTING.md) | Building, testing, adding migrations |

## Safety

**Hatchet runs model-written code on your machine, with no sandbox.** Verification executes whatever tests and build files the model wrote, with your user's permissions. The checks below narrow what the model can choose and what it can hide from you. They don't contain it. Use Hatchet on repositories you can afford to have changed, and in a VM or container if you want isolation.

What it does to limit the damage:

- **Clean tree required.** A run won't start with uncommitted changes, so rollbacks can't touch your work.
- **Separate branch.** Work stays on `factory/run-N`. Rollback refuses to run on any other branch, and nothing merges until you click Merge.
- **No unreviewed commands.** Verification commands proposed by Hatchet's planner only run if you approved them at plan review. Otherwise Hatchet runs your own command, or one it detects from the repository. A plan handed over through MCP counts as approved by whoever handed it over, and so do the extra checks handed over with it, but an MCP client can't approve commands proposed by Hatchet's planner. Extra checks are fixed when the run starts.
- **The check command is pinned.** A detected check command is recorded when the run starts. If the model's edits change what Hatchet detects, such as a new `package.json`, the run pauses instead of running the new command, until you choose Re-verify. A Bug Fixer patch also may not delete a test or change the files that define the check (`package.json`, solution and test project files, `Makefile` and the like) unless the subtask's plan lists them. Such a patch is refused and the fixer is told to fix the code instead.
- **Writes stay inside the repo.** A patch with an absolute path, a `..`, a symlink on the way, or a target in `.git` is rejected whole, before anything is written. That includes `.git` under another spelling: `.git.`, `.git ` with a trailing space, the Windows short name `GIT~1`, or `.git` with invisible Unicode characters in it. Any Windows short name that stands in for an existing file is refused, so a file can't be reached under a name the checks don't recognise. The path is checked again after it is resolved.
- **Config that runs code needs a plan.** Writes to `.github/`, `.claude/`, `.hatchet/`, `.vscode/`, `.husky/`, `.gitattributes`, `.gitmodules`, `.npmrc` and `nuget.config` only happen when the subtask's plan lists the file as a target, or you name it in guidance typed in Hatchet. Otherwise nothing is written and the run pauses. Guidance an MCP client sends doesn't count.
- **Secrets stay out of prompts and commits.** Files whose names mark them as secrets (`.env` and every `.env.*`, `local.settings.json`, `*.publishsettings`, `*.pem`, `*.pfx`, `id_rsa`, `secrets.json`, `credentials`, `*.tfstate` and similar) are not read into prompts, and new ones are never staged automatically. The run's log says so each time, so a file the commit needs isn't left out silently. Examples are still read: `.env.example`, `.env.sample`, `.env.template` and `local.settings.json.example`. The list is short on purpose: names that are often ordinary code or shared config, such as `secrets.ts`, `appsettings.Development.json` or `prod.tfvars`, are treated like any other file. This works on file names, so a secret in an ordinary file isn't caught, and one that is already tracked in the repository stays tracked.
- **Files Git ignores stay out of prompts.** A file that `.gitignore` (or your own exclude file) keeps out of the repository is never read into a prompt, even when a plan lists it, and neither it nor its name appears in the repository map the planner sees. The run's log names each file held back. A file you have committed is never treated as ignored, whatever the ignore rules say. Ask and reports are different: there Claude reads the repository's folder with its own tools, and can open an ignored file.
- **Reviews see everything that is committed.** A diff longer than the review limit (60,000 characters by default) is reviewed in parts, and every part must pass. A single file too long to review in full pauses the run for you, even if the reviewer approved, except package lock files. A review that passes but lists blocking issues counts as a rejection.
- **Git is held back from the repository's own settings.** Git runs with `core.fsmonitor` off and no external diff or text conversion program, so merely opening a repository doesn't run its programs. Hooks are ignored for read-only calls such as status and diff, but calls that change the repository, such as Hatchet's own commits and checkouts, still run them. Git calls have timeouts, and a branch name that starts with `-` is refused.
- **Commands get less to work with.** Environment variables that look like credentials (names ending in `_KEY`, `_TOKEN`, `_SECRET`, `_PASSWORD` or `_PAT`, or containing `SECRET`, `PASSWORD` or `CREDENTIAL`) are not passed to the commands Hatchet runs. On Windows each command runs in a Job Object, so whatever it started is killed when it ends. Detected .NET commands skip solution and project files whose names contain characters a shell could misread.
- **Claude gets less too.** Claude Code runs from Hatchet's own folder, loads only your own settings, never the repository's, asks for no permissions and is denied anything not allowed. Agent calls get no tools at all. Ask and reports get only Read, Grep and Glob, confined to the repository and the report's screenshots. The environment setting that would load a repository's `CLAUDE.md` is dropped, and Claude Code is not started through a `.cmd` shim with arguments that `cmd.exe` could misread.
- **Untrusted text is marked as data.** Specs, file contents, test output, diffs and skills go into prompts inside tagged blocks, and the agents are told to take instructions only from outside them. Guidance from you has its own block. Guidance an MCP client sends is labelled as the driving agent's and is not shown to the reviewer. This makes a prompt injection harder. It doesn't stop one, so the gates above are what limit the damage.
- **Local only.** The server binds to `localhost` and rejects other host names. Connections from other machines are refused, and so are requests from web pages other than Hatchet's own. The MCP endpoint needs the token shown in Settings. **The web UI has no login, on purpose.** Anyone who can open `localhost:5199` on this machine can use it, including starting runs and commands, and can read the MCP token in Settings. Don't run Hatchet on a machine shared with people you don't trust, and don't expose the port.
- **Nothing is pushed unless you ask.** Open PR pushes the run's branch to `origin` (or the only remote) without forcing, then opens a pull request into the base branch with the GitHub CLI (`gh`), signed in as you; run `gh auth login` once first. The run then closes and the repository goes back to the base branch. No agent or MCP client can push or open a pull request. Prepare PR still gives you the commands and the description if you'd rather run them yourself.
- **Ad hoc requests are yours to start.** Running the app or a command executes the repository's code, or the command you typed, with your user's permissions, in an isolated copy of the latest commit. Reports work the same way, and only files whose contents are PNG, JPEG, GIF or WebP pictures are accepted as screenshots, so a path to some other file is refused.

Found a security problem? Please report it privately; see [CONTRIBUTING.md](CONTRIBUTING.md#reporting-security-issues).

## Where things live

- **Database:** `%LOCALAPPDATA%\Hatchet\hatchet.db` on Windows, under `~/.local/share/Hatchet` on Linux. Set `ConnectionStrings__Factory` to move it.
- **Your own skills:** the `skills` folder next to the database. See [Skills](docs/skills.md).
- **Ad hoc copies:** the `adhoc` folder next to the database, one folder per repository and commit. Deleting the requests that used a copy removes it.
- **Screenshots:** the `attachments` folder next to the database, one folder per report. Deleting the report removes them.
- **Port:** `http://localhost:5199`, set by `Urls` in `src/Factory.Web/appsettings.json`. The tray app passes its own address, `--url`, which defaults to the same.
- **Tray app:** `%LOCALAPPDATA%\Hatchet\tray`, with Hatchet's log in the `logs` folder next to the database. Start at sign-in is the `Hatchet` task in Task Scheduler, which runs at your logon without administrator rights. (Older versions used a `Hatchet` value in your Run key, which Windows sometimes skipped; installing or toggling the menu item removes it.)

Keyboard: `Ctrl+B` toggles the subtask pane, `Ctrl+Alt+B` the agent pane, `Ctrl+J` the terminal panel. Pane edges can be dragged to resize.

## Project layout

```
LocalSoftwareFactory.sln
src/Factory.Contracts   Domain models, DTOs, state enums, strict JSON schemas
src/Factory.Engine      LLM client, Git workspace, command runner, skills, orchestrator
src/Factory.Web         Blazor Server UI, SQLite persistence (EF Core)
src/Hatchet.Tray        Windows tray app that starts, stops and watches Hatchet
tests/Factory.Tests     xUnit tests, including full pipeline runs against real Git repos
tests/Hatchet.Tray.Tests  Tray app tests (Windows only)
```

To build and test, see [CONTRIBUTING.md](CONTRIBUTING.md).

## License

[MIT](LICENSE). Hatchet runs model-written code on your machine, so read [Safety](#safety) first.
