using Xunit;

// These tests launch independent Kestrel and dotnet processes. Bound host startup
// concurrency on developer laptops; do not retry business commands or alter timeouts in production.
[assembly: CollectionBehavior(MaxParallelThreads = 2)]
