using System;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

namespace _42.Utils.Async;

/// <summary>
/// A lazy value that is computed asynchronously and can be awaited.
/// The idiom of Stephen Toub's post "AsyncLazy&lt;T&gt;" (https://devblogs.microsoft.com/pfxteam/asynclazyt/).
/// </summary>
/// <typeparam name="T">The type of the value.</typeparam>
public class AsyncLazy<T> : Lazy<Task<T>>
{
    public AsyncLazy(Func<T> valueFactory)
        : base(() => Task.Factory.StartNew(valueFactory, default, TaskCreationOptions.None, TaskScheduler.Current))
    {
        // no operation
    }

    public AsyncLazy(Func<Task<T>> taskFactory)
        : base(() => Task.Factory.StartNew(taskFactory, default, TaskCreationOptions.None, TaskScheduler.Current)
            .Unwrap())
    {
        // no operation
    }

    public TaskAwaiter<T> GetAwaiter()
    {
        return Value.GetAwaiter();
    }
}
