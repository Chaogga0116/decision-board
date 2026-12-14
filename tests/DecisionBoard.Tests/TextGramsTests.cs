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

public class TextGramsTests
{
    [Fact]
    public void TextGrams_CjkAndAlphanumeric()
    {
        Assert.Equal(new[] { "付款", "款匯", "匯出", "a12", "單" }, TextGrams.Split("付款匯出 A12 A12，單"));
        Assert.Equal(new[] { "𠀀𠀁" }, TextGrams.Split("𠀀𠀁"));
        Assert.Empty(TextGrams.Question("為什麼請問是否可以嗎呢"));
    }
}
