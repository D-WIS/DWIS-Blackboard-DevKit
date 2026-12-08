# Test vectors

The material the API page [`docs/api.md`](../docs/api.md) is generated from (M6.11, Appendix I.5 of the design): real inputs and outputs of the Blackboard API 2, so that an implementer of a client or of a Blackboard has something to test against (the `dwis-client-implementation` skill of milestone 6 points here).

| Folder | What | Where it comes from |
|---|---|---|
| `methods/` | the nine methods of `DDHubServer`, one JSON file each (plus `inject-refused.json`): the input argument and its file, the status answered, every output as the declared argument name and the value | recorded from the Rig Edition's lab-in-a-box by `tools/DWIS.DevKit.Vectors` (below) |
| `methods/inputs/` | the inputs: `inject.manifest.json` (the manifest of `Inject` and `Delete`, the old server's compatibility manifest), `update.manifest.json` (the same with a variable and a node added, for `Update`), `query.sparql` (the query of `RegisterQuery`, `ResolveQuery` and `UnregisterQuery`) | this repository |
| `manifests/` | the manifest library: real manifests from the projects that wrote them, each with the report the semantic service is expected to return for it; its README says the origin and the licence of each | copied from `fixtures/manifests/library` of [DWIS-Blackboard-Tests](https://github.com/D-WIS/DWIS-Blackboard-Tests) by `sync.sh` |
| `old-server/` | the old server's answers to one manifest and one query, recorded byte for byte (T-BC-3) | copied from `fixtures/compatibility/old-server` of the Tests repository by `sync.sh` |

**To refresh the copies** when the Tests repository changes them (the pull request workflow runs the script and fails when the copy is behind):

```bash
vectors/sync.sh                                                  # clones DWIS-Blackboard-Tests main
TESTS_SOURCE=/path/to/DWIS-Blackboard-Tests vectors/sync.sh      # or from a checkout
```

**To record the methods again** when the API changes what it answers (the pull request workflow records against the lab and compares with the committed files, after making equal what changes from one run to the next: the namespace indexes, the session part of the query node ids, the order of arrays):

```bash
lab/lab.sh up                                                    # a fresh lab, so that the indexes are the first ones
dotnet run --project tools/DWIS.DevKit.Vectors -c Release -- --endpoint opc.tcp://localhost:48030 --inputs vectors/methods/inputs --out vectors/methods
python3 -I vectors/make-api-page.py                              # the page from the vectors
```

Review the diff and commit the vectors with the page: a change here is a change of the API, on purpose, in the pull request that makes it.
