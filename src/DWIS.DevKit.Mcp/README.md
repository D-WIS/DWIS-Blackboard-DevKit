# DWIS.DevKit.Mcp

The MCP server of the DWIS Blackboard Rig Edition as a .NET tool (decision D-84 of the design): a program an AI assistant starts and talks to over its standard input and output, with five tools that validate and inject manifests, query the Blackboard, find signals and search its vocabulary, over OPC UA through the unchanged C# client.

```bash
dotnet tool install -g DWIS.DevKit.Mcp --prerelease
dwis-blackboard-mcp
```

Two environment variables say where the Blackboard is; the defaults are the lab-in-a-box on this machine: `BLACKBOARD_URL` (`opc.tcp://localhost:48030`) and `DWIS_SEMANTIC_API` (`http://localhost:8080/api/v1`). Register it in Claude Code with `claude mcp add dwis-blackboard -- dwis-blackboard-mcp`, or in any client that takes a JSON configuration with `"command": "dwis-blackboard-mcp"`.

The same server is the image `digiwells/dwis.blackboard.mcp` and the plugin of the repository [DWIS-Blackboard-DevKit](https://github.com/D-WIS/DWIS-Blackboard-DevKit), whose README says more: the tools, the lab-in-a-box, the skills. Licence MIT.
