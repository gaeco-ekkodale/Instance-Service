# Memory

The graph is in ArcadeDB, values, rights and the model in PostgreSQL; the process holds only the
work in hand. The whole graph is read in pages and mapped while it is written; state topic batches
are released after their flush; librdkafka fetches up to 4 MB and buffers up to 8 MB
(`KafkaOptions.LimitBuffers`). `IdleMemoryTrimmer` runs a compacting collection and `malloc_trim`
once the service is quiet after at least 64 MB of work.

Runtime settings in `_docker/docker-compose.yml`:

| Setting | Why |
|---|---|
| `DOTNET_gcServer=0` | workstation GC: one heap instead of one per core |
| `DOTNET_GCConserveMemory=5` | compacts sooner rather than growing the heap |
| `DOTNET_GCHeapHardLimit=0x30000000` | 768 MB cap for the GC heap |
| `DOTNET_TieredPGO=0` | no instrumented code for profile-guided optimization |
| `MALLOC_ARENA_MAX=2` | two glibc arenas instead of eight per core (librdkafka threads) |

ArcadeDB runs with `-Xmx1g -XX:SoftMaxHeapSize=384m` so ZGC collects early and returns memory.
