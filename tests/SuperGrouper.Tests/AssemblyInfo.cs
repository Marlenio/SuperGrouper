using Xunit;

// The tests use shared resources (ConfigService has static state):
// parallelization between test classes is disabled.
[assembly: CollectionBehavior(DisableTestParallelization = true)]