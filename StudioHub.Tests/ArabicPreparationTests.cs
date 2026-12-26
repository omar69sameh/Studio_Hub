using Xunit;

namespace StudioHub.Tests;

public class ArabicPreparationTests : TemporaryStoreTest
{
    [Fact]
    public async Task StartingInBackgroundSharesTheSameTranslationWithReaders()
    {
        int calls=0;
        var answer=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var started=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var queue=new ArabicPreparation(null,(_,token)=>{
            Interlocked.Increment(ref calls);
            started.TrySetResult();
            return answer.Task.WaitAsync(token);
        });
        var preparing=queue.PrepareAsync("A\nB");
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var reader=queue.Get("A\r\nB");
        Assert.False(reader.IsCompleted);
        answer.SetResult("ملخص");
        await preparing;
        Assert.Equal("ملخص",await reader);
        Assert.Equal("ملخص",await queue.Get("A\nB"));
        Assert.Equal(1,calls);
    }

    [Fact]
    public async Task SavedTranslationSurvivesReopeningButNeverReplacesEditedText()
    {
        string id;
        using (var store=TestAccounts.Open(storePath))
        using (var queue=new ArabicPreparation(store,(_,_)=>Task.FromResult("جناح")))
        {
            id=store.Create("Test","Agency","Egypt",false,"File","",[],"Booth",null).Id;
            await queue.PrepareAsync("Booth",id);
        }
        using var reopened=TestAccounts.Open(storePath);
        using var reader=new ArabicPreparation(reopened,(_,_)=>throw new Exception("Unexpected inference"));
        Assert.Equal("جناح",await reader.Get("Booth"));
        reopened.SaveBriefSummary(id,"Changed",null);
        await reader.PrepareAsync("Booth",id);
        var current=reopened.Projects.Single(p=>p.Id==id);
        Assert.Null(current.ArabicBrief);
        Assert.Equal("Changed",current.BriefSummary);
    }

    [Fact]
    public async Task AnEditDuringInferenceDiscardsTheLateResult()
    {
        using var store=TestAccounts.Open(storePath);
        var answer=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var queue=new ArabicPreparation(store,(_,_)=>answer.Task);
        var id=store.Create("Test","Agency","Egypt",false,"File","",[],"First",null).Id;
        var pending=queue.PrepareAsync("First",id);
        store.SaveBriefSummary(id,"Second",null);
        answer.SetResult("ترجمة قديمة");
        await pending;
        Assert.Null(store.Projects.Single(p=>p.Id==id).ArabicBrief);
    }

    [Fact]
    public async Task FailedAutomaticTranslationCanRetryAndClosingStopsPendingWork()
    {
        int calls=0;
        var queue=new ArabicPreparation(null,(_,token)=>Interlocked.Increment(ref calls) switch
        {
            1=>throw new InvalidOperationException("Unavailable"),
            2=>Task.FromResult("ملخص"),
            _=>new TaskCompletionSource<string>().Task.WaitAsync(token)
        });
        await queue.PrepareAsync("Summary");
        Assert.Equal("ملخص",await queue.Get("Summary"));
        var pending=queue.Get("Changed");
        queue.Dispose();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>pending);
    }
}
