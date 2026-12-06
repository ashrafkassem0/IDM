using Xunit;

// WPF window construction touches static dictionaries that are not safe across threads.
// Window tests stay in one process and run one at a time.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
