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

public class ControlledAi : IAiProvider
{
    public string Name => "demo";
    public Func<ProposalInput, CancellationToken, Task<Proposal>>? Propose;
    public Func<AnswerInput, CancellationToken, Task<Answer>>? Answer;
    public readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public bool Block;
    public int Answers;
    public async Task<Proposal> ProposeAsync(ProposalInput input, CancellationToken token)
    {
        Started.TrySetResult();
        if (Block) await Release.Task.WaitAsync(token);
        return Propose is null ? await new DemoAiProvider().ProposeAsync(input, token) : await Propose(input, token);
    }
    public Func<ReviewInput, CancellationToken, Task<Review>>? Review;
    public Task<Review> ReviewAsync(ReviewInput input, CancellationToken token) =>
        Review is null ? new DemoAiProvider().ReviewAsync(input, token) : Review(input, token);
    public Task<Answer> AnswerAsync(AnswerInput input, CancellationToken token)
    {
        Interlocked.Increment(ref Answers);
        return Answer is null ? new DemoAiProvider().AnswerAsync(input, token) : Answer(input, token);
    }
}

