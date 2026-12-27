using OwOWinDeployer.App.ViewModels.Tools;
using Xunit;

namespace OwOWinDeployer.App.Tests;

[Collection("Language")]
public class StringToolsTests
{
    [Fact]
    public void A_failed_run_leaves_no_output_to_copy()
    {
        var tool = new Base64ToolViewModel { InputText = "hello" };
        tool.EncodeCommand.Execute(null);
        Assert.Equal("aGVsbG8=", tool.OutputText);

        tool.InputText = "not base64!";
        tool.DecodeCommand.Execute(null);
        Assert.True(tool.IsError);
        Assert.Equal("", tool.OutputText);

        tool.InputText = "aGVsbG8=";
        tool.DecodeCommand.Execute(null);
        Assert.False(tool.IsError);
        Assert.Equal("hello", tool.OutputText);
    }

    [Fact]
    public void Formatting_json_keeps_non_ascii_text_as_typed()
    {
        var tool = new JsonToolViewModel { InputText = "{\"名称\":\"中文 <a&b>\"}" };
        tool.FormatCommand.Execute(null);
        Assert.Contains("\"名称\": \"中文 <a&b>\"", tool.OutputText);
    }

    [Fact]
    public void A_password_needs_at_least_one_character_set()
    {
        var tool = new PasswordToolViewModel { IncludeUpper = false, IncludeLower = false, IncludeNumbers = false, IncludeSymbols = false };
        tool.GenerateCommand.Execute(null);
        Assert.True(tool.IsError);

        tool.IncludeNumbers = true;
        tool.GenerateCommand.Execute(null);
        Assert.False(tool.IsError);
        Assert.Matches("^[0-9]{16}$", tool.OutputText);
    }

    [Fact]
    public void Every_empty_result_box_says_what_to_do()
    {
        var tools = new StringToolsViewModel();
        var hints = new[] { tools.Base64.EmptyHint, tools.Url.EmptyHint, tools.Json.EmptyHint, tools.Hash.EmptyHint, tools.Password.EmptyHint, tools.Uuid.EmptyHint };
        Assert.All(hints, h => Assert.DoesNotContain("strtools.", h));
        Assert.Equal(hints.Length, hints.Distinct().Count());

        Assert.False(tools.Uuid.HasOutput);
        tools.Uuid.GenerateV4Command.Execute(null);
        Assert.True(tools.Uuid.HasOutput);
    }
}
