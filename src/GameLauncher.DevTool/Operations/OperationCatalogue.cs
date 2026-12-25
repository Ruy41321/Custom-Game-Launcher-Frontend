namespace GameLauncher.DevTool.Operations;

public static class OperationCatalogue
{
    public static IReadOnlyList<Operation> All { get; } =
        [.. BuildOperations.All(), .. PageOperations.All()];
}
