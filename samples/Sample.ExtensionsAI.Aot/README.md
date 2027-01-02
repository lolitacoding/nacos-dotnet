# Extensions.AI Native AOT smoke sample

This executable exercises the AI adapter without a running Nacos server or language model.
It uses the actual shared Nacos client and dependency injection registrations, with a typed
HTTP client factory providing deterministic registry and MCP responses in memory.

The sample reads a prompt through the core client's generated JSON metadata, renders its default
variable, and runs `UseNacosPrompt` for normal and streaming requests. It discovers an MCP session,
lists its tools, invokes an `AIFunction`, and performs a complete `UseFunctionInvocation` round trip
with a typed model stub using normal responses. Streaming requests exercise the prompt middleware.
It also checks session and shared-client disposal.

JSON reflection is disabled. Fixture responses use raw JSON and `Utf8JsonWriter`; function
arguments use `JsonElement` values, so the sample does not require runtime DTO discovery.
The AOT and trimming analyzers and linker/compiler warnings are treated as errors.

Publish and run on a Windows machine with the Native AOT prerequisites installed:

```powershell
dotnet publish samples/Sample.ExtensionsAI.Aot -c Release -r win-x64
./samples/Sample.ExtensionsAI.Aot/bin/Release/net11.0/win-x64/publish/Sample.ExtensionsAI.Aot.exe
```

On Linux with the .NET SDK, C compiler and Native AOT system dependencies:

```sh
dotnet publish samples/Sample.ExtensionsAI.Aot -c Release -r linux-x64
./samples/Sample.ExtensionsAI.Aot/bin/Release/net11.0/linux-x64/publish/Sample.ExtensionsAI.Aot
```

A successful run prints `Extensions.AI smoke passed`, followed by the runtime
`IsDynamicCodeSupported` and `JsonSerializer.IsReflectionEnabledByDefault` values.
An assertion failure terminates the process with a nonzero exit code.
