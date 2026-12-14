using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using DecisionBoard.Api.Domain;
using DecisionBoard.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;
using System.Collections.Concurrent;
using static DecisionBoard.Tests.TestSupport;

namespace DecisionBoard.Tests;

[CollectionDefinition("主控台", DisableParallelization = true)]
public class ConsoleCollection;

[Collection("主控台")]
public class SeedPasswordTests
{
    [Fact]
    public async Task GeneratedPassword_ConsoleOnceNeverLogger()
    {
        var original = Console.Out;
        using var output = new StringWriter();
        var first = new TestApp { ConfigurePassword = false, DeleteDatabase = false, LogLevel = "Information" };
        string generated;
        try
        {
            Console.SetOut(output);
            using var client = first.CreateClient();
            var line = Assert.Single(output.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
            generated = line.Split('：')[1];
            Assert.Equal(16, generated.Length);
            await Json(await client.PostAsJsonAsync("/api/auth/login", new { userName = "an", password = generated }));
            Assert.DoesNotContain(first.Logs.Messages, m => m.Contains(generated, StringComparison.Ordinal));
        }
        finally { Console.SetOut(original); first.Dispose(); }
        using var second = new TestApp { DatabasePath = first.DatabasePath, ConfigurePassword = false, LogLevel = "Information" };
        try
        {
            output.GetStringBuilder().Clear();
            Console.SetOut(output);
            using var client = second.CreateClient();
            await Json(await client.PostAsJsonAsync("/api/auth/login", new { userName = "an", password = generated }));
            Assert.Equal("", output.ToString());
            Assert.DoesNotContain(second.Logs.Messages, m => m.Contains(generated, StringComparison.Ordinal));
        }
        finally { Console.SetOut(original); }
    }
}
