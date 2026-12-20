using Xunit;

// I test usano risorse condivise (ConfigService ha stato statico):
// la parallelizzazione tra classi di test viene disattivata.
[assembly: CollectionBehavior(DisableTestParallelization = true)]