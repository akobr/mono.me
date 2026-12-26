namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

/// <summary>What a crumb of <see cref="BlockingCrumbs"/> waits for.</summary>
public enum BlockingCall
{
    ExecuteByKey,
    ExecuteByKeyWithInput,
    ExecuteByKeyWithOutput,
    ExecuteByKeyWithInputAndOutput,
    ExecuteByName,
    ExecuteByNameWithInputAndOutput,
    StartByKey,
    StartByKeyWithInput,
    StartByName,
    Executor,
    SynchronizedCrumb,
    GrainThatIsNoCrumb,
    AsyncMethodOfItsOwn,
}
