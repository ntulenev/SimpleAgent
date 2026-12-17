namespace SimpleAgent.Hosting;

/// <summary>Supplies the original public worker constructor with its store's dispatch queue.</summary>
internal interface IWorkDispatchSource
{
    /// <summary>Gets the dispatcher associated with the same database.</summary>
    IWorkDispatcher Dispatcher { get; }
}
