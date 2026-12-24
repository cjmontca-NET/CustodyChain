# Lessons learned in CaseFlow (apply to every portfolio project)

These are real problems found while building CaseFlow on .NET 10 / Aspire 17 (December 2026). Follow them from day one.

## SDK and build
- `global.json`: SDK `10.0.100` with `"rollForward": "latestFeature"`. Developer machine has SDK 10.0.405 in `~/.dotnet` (Ubuntu MATE 22.04).
- **Central Package Management** (`Directory.Packages.props`), no versions in csproj files.
- `Directory.Build.props`: `net10.0`, `Nullable`, `ImplicitUsings`, `TreatWarningsAsErrors=true`, `AnalysisLevel=latest-recommended`. Keep the build at **0 warnings**. Silence noisy analyzers only with a curated `NoWarn` list (CaseFlow used: MEAI001, MAAI001, CA1848, CA1873, CA1515, CA1062, CA1031, CA2007, CA1716, CA1707, CA1002, CA2227, CA1819, CA1305, CA1307, CA1309, CA1311, CA1304, CA1822, CA1859, CA5394).
- Solution file in the new **`.slnx`** format (`dotnet new sln --format slnx`).

## Aspire 17
- The AppHost uses **`Microsoft.NET.Sdk`** + packages `Aspire.Hosting.AppHost` and `Aspire.Hosting.Dotnet`. Add services with `builder.AddDotnetProject("name", "../relative/path")`.
- **Do not** use `Aspire.AppHost.Sdk` or `AddProject<Projects.X>()`: obsolete in Aspire 17 (warning ASPIRE012 → error with warnings-as-errors).
- A `ServiceDefaults` project with OpenTelemetry (add sources `Microsoft.Extensions.AI` and `Microsoft.Agents.AI*`), health checks (`/health`, `/alive`), resilience and service discovery.
- CommunityToolkit integrations: `CommunityToolkit.Aspire.Hosting.Ollama` / `CommunityToolkit.Aspire.OllamaSharp` 17.x work; `CommunityToolkit.Aspire.Hosting.Dapr` latest stable is 13.0.0 and works with Aspire 17.
- First run downloads container images and Ollama models: resources that `WaitFor` the model stay in *Waiting* for minutes. That's normal.

## AI
- Microsoft Agent Framework 1.x (`Microsoft.Agents.AI`) on top of `Microsoft.Extensions.AI.IChatClient`.
  - `chatClient.AsAIAgent(instructions:, name:, description:, tools:, loggerFactory:)`
  - Structured output: `agent.RunAsync<T>(prompt, cancellationToken: ct)` → `.Result`
  - Tools: `AIFunctionFactory.Create(method)` with `[Description]` attributes.
- Ollama locally (model must support tool calling: `qwen3:4b` default, `llama3.2` alternative). The laptop has an NVIDIA GTX 1050 Max-Q (low VRAM): prefer small models; GPU support is optional (`.WithGPUSupport()` + nvidia-container-toolkit).
- Always: typed output, deterministic guardrails after the model, user text delimited and treated as data, unit tests with a **fake `IChatClient`** (never a real LLM in unit tests).

## Tests
- xUnit v3 on **Microsoft Testing Platform**: add to `global.json` → `"test": { "runner": "Microsoft.Testing.Platform" }` (VSTest fails on the .NET 10 SDK).
- Test projects: `OutputType=Exe`, packages `Microsoft.NET.Test.Sdk`, `xunit.v3`, `xunit.runner.visualstudio`, and `<Using Include="Xunit" />`.
- Use `TestContext.Current.CancellationToken` in async tests (xUnit analyzer requires it).
- Records containing lists compare by reference: compare fields, not whole records.
- If something is persisted as JSON, add a round-trip test with `JsonSerializerOptions.Web`.

## Repo hygiene
- English for code, comments, commits and docs. Never mention real clients or former employers.
- `README.md` (what it shows, how to run, badges), `docs/architecture.md` (mermaid), `docs/adr/000N-*.md`, `docs/roadmap.md`, `requests.http`, MIT `LICENSE`, `.gitattributes` (`* text=auto eol=lf`), GitHub Actions CI (restore → build Release → test).
- One feature per PR / meaningful commit history. Update `AGENTS.md` "Current status" at the end of each step.
- GitHub account for .NET projects: `cjmontca-NET`. Blockchain work lives in `cjmontcablockchain`.
