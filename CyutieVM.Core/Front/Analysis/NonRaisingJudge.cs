using AsmResolver.DotNet;

namespace CyutieVM.Core.Front.Analysis;

internal delegate NonRaisingStep NonRaisingJudge(MethodDefinition owner, int at, out MethodDefinition? callee);
