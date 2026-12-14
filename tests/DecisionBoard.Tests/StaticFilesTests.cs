using System.Net;
using static DecisionBoard.Tests.TestSupport;

namespace DecisionBoard.Tests;

public class StaticFilesTests
{
    [Fact]
    public async Task Home_ServesIndexHtml()
    {
        using var app = new TestApp();
        using var client = app.CreateClient();
        var response = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType!.MediaType);
        Assert.Contains("<div id=\"app\">", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task UnknownApiPath_StaysNotFoundAndNeverReturnsHome()
    {
        using var app = new TestApp();
        using var client = await app.Login();
        var response = await client.GetAsync("/api/nothing-here");
        await Error(response, 404, "not_found");
    }

    [Fact]
    public async Task UnknownProjectApiPath_KeepsProblemJson()
    {
        using var app = new TestApp();
        using var client = await app.Login();
        await Error(await client.GetAsync("/api/projects/999/board"), 404, "not_found");
    }

    [Fact]
    public async Task Swagger_StillWorks()
    {
        using var app = new TestApp();
        using var client = app.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/swagger/v1/swagger.json")).StatusCode);
    }
}
