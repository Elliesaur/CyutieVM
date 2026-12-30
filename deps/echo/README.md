# Echo packages

These five packages are [Echo](https://github.com/Washi1337/Echo) by Washi, built from a fork that carries fixes
CyutieVM needs and that have not reached an Echo release yet.

| | |
|---|---|
| Source | <https://github.com/Elliesaur/Echo/tree/feat/helpers-and-filters> |
| Commit | `7c491301ee4725859c8a484a98172c5c06f073a8` |
| Version | `1.0.0-cyutie.1` |
| Licence | LGPL-3.0 ([LICENSE.md](LICENSE.md)) |

The fork changes:

- dominator trees: the parent is recorded when a node is visited and unreachable predecessors are skipped. Exception
  handlers use one edge model with no edge from a filter to an outer handler.
- strongly connected components: the fill order is fixed and a search can take an edge filter.
- `DepthFirstTraversal.EdgeFilter` and `TreeNodeBase.GetDescendants()`.

`nuget.config` maps every `Echo*` package to this folder. A restore works offline and never mixes these packages with
the ones on nuget.org.

## Rebuilding them

Check out the commit above. Then build and pack each of `Echo`, `Echo.ControlFlow`, `Echo.DataFlow`, `Echo.Ast` and
`Echo.Platforms.AsmResolver`:

```
dotnet build -c Release -p:VersionSuffix=cyutie.1
dotnet pack -c Release --no-build -p:VersionSuffix=cyutie.1
```

Packing without building first fails. The net6.0 outputs are missing then. Replace the files here with the new packages.
If you change the suffix, change the four `PackageReference` versions in `CyutieVM.Core.csproj` to match.

When an Echo release contains these fixes, this folder and the `echo` source in `nuget.config` can be removed.
