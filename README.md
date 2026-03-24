# VB.NET Dead Code Analyzer

Roslyn-based static analysis tool for detecting dead code in VB.NET projects.

## Prerequisites
- .NET 8 SDK
- Node.js 18+
- Visual Studio Build Tools (for MSBuildLocator)

## Run
```bash
node orchestrator/index.js "C:/path/to/YourVBProject"
```

## Architecture

```
Node.js (index.js)
  spawns: dotnet run -- <path.vbproj>
  parses: JSON from stdout
  writes: dead_code_report.txt

.NET Roslyn Analyzer
  Program.cs              entry point, loads workspace
  Collectors/
    SymbolCollector.cs    declares every symbol (methods, types, fields, etc.)
    ReferenceCollector.cs references every symbol (all call sites, usages)
  Analysis/
    DeadCodeEngine.cs     orchestrates all passes, pure syntax-walk approach
    ImportAnalyzer.cs     semantic namespace-based import detection
  SafeList/
    SafeListBuilder.cs    symbols that must never be flagged dead
  Models/
    DeadCodeReport.cs     output model
```

## How dead code is detected

**Pass 1** — `SymbolCollector` walks every syntax tree and records every declared symbol.

**Pass 2** — `ReferenceCollector` walks every syntax tree and records every referenced symbol into `usedSymbols`. Both passes use symbols from the same `Compilation` instance, guaranteeing `SymbolEqualityComparer` comparisons work correctly.

**Pass 3** — `ExpandInterfaceImplementations`: when `_service.CreateOrder()` is called via `IOrderService`, Roslyn resolves to the interface method. This pass finds all concrete implementations of every interface method in `usedSymbols` and adds them — so `OrderService.CreateOrder` becomes live. Critically, only implementations of **called** interface methods are expanded. An uncalled `CancelOrder` implementation stays dead.

**Pass 4** — `SafeListBuilder` adds symbols that must always be live: entry points (`Main`, `Application_Start`), attribute-decorated members, override/virtual methods, event handlers (`Handles`, `AddHandler`), DI registrations, and reflection candidates (name appears in a string literal).

**Pass 5** — Rules: any declared symbol not in `usedSymbols` and not in the safe-list is dead.

**Pass 6** — `ImportAnalyzer` uses semantic namespace resolution. `Import System` stays live if any `System.*` member is used. `Import System.Text` is only live if `StringBuilder` etc. are explicitly referenced.

## What is detected

| Kind | Rule |
|------|------|
| Methods (incl. public) | Not called anywhere in project |
| Classes / Interfaces / Modules | Not instantiated or referenced |
| Fields | Never read (write-only = flagged separately) |
| Constants | Never referenced |
| Enum / Enum members | Type or member never used |
| Properties | Never accessed |
| Events | Never raised or subscribed |
| Parameters | Not used inside method body |
| Local variables | Declared but never read |
| Imports | Namespace not referenced in that file |

## Safe-listed (never flagged)

- `Main`, `Application_Start`, `Configure`, and other framework entry points
- Attribute-decorated members (`[HttpGet]`, `[TestMethod]`, `[DataMember]`, etc.)
- `Override` and `Virtual` methods (called via base reference)
- `Handles` clause handlers and `AddHandler` targets
- DI registrations (`AddScoped`, `AddTransient`, `AddSingleton`, etc.)
- Methods whose name appears in any string literal (reflection candidates)
- Compiler-generated members
