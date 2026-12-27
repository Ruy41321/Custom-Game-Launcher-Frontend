using GameLauncher.Core.Models;
using GameLauncher.DevTool.Operations;

namespace GameLauncher.DevTool.Tests;

public sealed class OperationCatalogueTests
{
    [Fact]
    public void EveryOperationHasItsOwnName()
    {
        Assert.Equal(OperationCatalogue.All.Count, OperationCatalogue.All.Select(item => item.ToolName).Distinct().Count());
        Assert.All(OperationCatalogue.All, item => Assert.Equal(
            item.Parameters.Count, item.Parameters.Select(parameter => parameter.Name).Distinct().Count()));
    }

    [Fact]
    public void WhateverDeletesPublishesOrWithdrawsSaysWhatWillHappenFirst() =>
        Assert.All(
            OperationCatalogue.All.Where(item =>
                item.Verb is "delete" or "withdraw" or "rollback" or "visibility"
                || (item.Verb == "publish")),
            item => Assert.NotNull(item.Plan));

    [Fact]
    public void EveryScopeIsOfUseToSomeOperation() =>
        Assert.All(TokenScopes.All, scope => Assert.Contains(
            OperationCatalogue.All,
            item => item.Scopes.Contains(scope) || item.AnyScopeOf.Contains(scope)));
}
