using System.Collections.Generic;

namespace Wander.Views;

/// <summary>What a folder looked like, to find it the same after a refresh or a change of tab.</summary>
public sealed record ViewState(string Path, string Filter, HashSet<string> Selected, string? Current, string? Anchor, int Index, double X, double Y);
