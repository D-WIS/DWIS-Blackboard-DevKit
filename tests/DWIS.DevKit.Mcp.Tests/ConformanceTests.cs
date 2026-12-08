namespace DWIS.DevKit.Mcp.Tests;

/// <summary>How run_conformance (M6.9) chooses the way to run the suite, what it passes it and how it reads the report, without running it.</summary>
public sealed class ConformanceTests
{
    private const string Lab = "opc.tcp://localhost:48030";
    private const string Image = "digiwells/dwis.blackboard.conformance:edge";

    [Fact]
    public void The_command_named_by_the_variable_comes_first_and_keeps_the_servers_endpoint()
    {
        var plan = Conformance.Resolve(null, Lab, "dotnet \"C:/a folder/DWIS.Blackboard.Conformance.dll\"", "/app/conformance/x.dll", Image, "dwis-lab_default", null, _ => true, _ => true);

        plan.Route.Should().Be("command");
        plan.Command.Should().Equal("dotnet", "C:/a folder/DWIS.Blackboard.Conformance.dll");
        plan.Endpoint.Should().Be(Lab);
    }

    [Fact]
    public void The_suite_shipped_in_the_image_comes_before_docker()
    {
        var plan = Conformance.Resolve(null, "opc.tcp://realtime:48030", null, "/app/conformance/DWIS.Blackboard.Conformance.dll", Image, "dwis-lab_default", null, path => path.StartsWith("/app", StringComparison.Ordinal), _ => true);

        plan.Route.Should().Be("dll");
        plan.Command.Should().Equal("dotnet", "/app/conformance/DWIS.Blackboard.Conformance.dll");
        plan.Endpoint.Should().Be("opc.tcp://realtime:48030");
    }

    [Fact]
    public void Docker_runs_the_image_on_the_labs_network_and_reaches_a_localhost_Blackboard_by_the_services_name()
    {
        var plan = Conformance.Resolve(null, Lab, null, "/app/conformance/missing.dll", Image, "dwis-lab_default", null, _ => false, program => program == "docker");

        plan.Route.Should().Be("image");
        plan.Command.Should().Equal("docker", "run", "--rm", "--network", "dwis-lab_default", Image);
        plan.Endpoint.Should().Be("opc.tcp://realtime:48030", "localhost inside the container is not this machine");

        var remote = Conformance.Resolve(null, "opc.tcp://rig-server:48030", null, null, Image, "dwis-lab_default", null, _ => false, _ => true);
        remote.Endpoint.Should().Be("opc.tcp://rig-server:48030");

        var given = Conformance.Resolve("opc.tcp://host.docker.internal:48032", Lab, null, null, Image, "dwis-lab_default", "opc.tcp://ignored:1", _ => false, _ => true);
        given.Endpoint.Should().Be("opc.tcp://host.docker.internal:48032", "the endpoint given wins over the variable");

        var variable = Conformance.Resolve(null, Lab, null, null, Image, "dwis-lab_default", "opc.tcp://host.docker.internal:48032", _ => false, _ => true);
        variable.Endpoint.Should().Be("opc.tcp://host.docker.internal:48032");
    }

    [Fact]
    public void Without_any_way_to_run_the_suite_the_reason_names_the_three()
    {
        var act = () => Conformance.Resolve(null, Lab, null, null, Image, "dwis-lab_default", null, _ => false, _ => false);

        act.Should().Throw<InvalidOperationException>().WithMessage("*DWIS_CONFORMANCE_COMMAND*DWIS_CONFORMANCE_DLL*docker*");
    }

    [Fact]
    public void The_arguments_mount_the_reports_and_the_manifests_on_the_docker_way_and_name_them_on_the_others()
    {
        var docker = new Conformance.Plan(["docker", "run", "--rm", "--network", "dwis-lab_default", Image], "opc.tcp://realtime:48030", "image");
        Conformance.Arguments(docker, "/home/me/manifests", "/tmp/reports").Should().Equal(
            "run", "--rm", "--network", "dwis-lab_default", "-v", "/tmp/reports:/reports", "-v", "/home/me/manifests:/manifests:ro", Image,
            "--endpoint", "opc.tcp://realtime:48030", "--report-json", "/reports/report.json", "--manifests", "/manifests");
        Conformance.Arguments(docker, null, "/tmp/reports").Should().Equal(
            "run", "--rm", "--network", "dwis-lab_default", "-v", "/tmp/reports:/reports", Image, "--endpoint", "opc.tcp://realtime:48030", "--report-json", "/reports/report.json");

        var dll = new Conformance.Plan(["dotnet", "/app/conformance/DWIS.Blackboard.Conformance.dll"], Lab, "dll");
        Conformance.Arguments(dll, "/home/me/manifests", "/tmp/reports").Should().Equal(
            "/app/conformance/DWIS.Blackboard.Conformance.dll", "--endpoint", Lab, "--report-json", Path.Combine("/tmp/reports", "report.json"), "--manifests", "/home/me/manifests");
    }

    [Fact]
    public void The_report_is_read_from_the_suites_JSON_file()
    {
        const string json = """
            {
              "endpoint": "opc.tcp://realtime:48030", "ranAt": "2026-12-08T10:00:00Z", "passed": 1, "failed": 1, "skipped": 1,
              "checks": [
                { "id": "C-01", "name": "the DDHubServer object is under Objects, found by browse name", "passed": true, "reason": "", "ms": 12, "skipped": false },
                { "id": "C-03", "name": "Inject answers for x: a ManifestInjectionResult, or BadInvalidArgument when the service refuses it", "passed": false, "reason": "the answer had no provided variables", "ms": 5, "skipped": false },
                { "id": "C-13", "name": "a user not bound to the suite's provider is refused", "passed": true, "reason": "no second user given (--second-user and --second-password-file; the lab profile allows everything)", "ms": 0, "skipped": true }
              ]
            }
            """;

        var (checks, summary) = Conformance.ParseReport(json);

        checks.Should().Equal(
            new Conformance.Check("C-01", "the DDHubServer object is under Objects, found by browse name", "pass", null, 12),
            new Conformance.Check("C-03", "Inject answers for x: a ManifestInjectionResult, or BadInvalidArgument when the service refuses it", "fail", "the answer had no provided variables", 5),
            new Conformance.Check("C-13", "a user not bound to the suite's provider is refused", "skip", "no second user given (--second-user and --second-password-file; the lab profile allows everything)", null));
        summary.Should().Be("FAILED (1 passed, 1 failed, 1 skipped)");
    }

    [Fact]
    public void Without_the_file_the_report_is_read_from_the_suites_lines()
    {
        const string output = """
            conformance suite against opc.tcp://realtime:48030 (no security, anonymous), 0 manifest(s) plus the suite's own, 2026-12-08 10:00:00 UTC
            PASS  C-01 the DDHubServer object is under Objects, found by browse name (12 ms)
            PASS  C-02 the nine methods are children of the object (as the old server declares them) (7 ms)
            FAIL  C-03 Inject answers for x: a ManifestInjectionResult, or BadInvalidArgument: the answer had no provided variables (5 ms)
            SKIP  C-13 a user not bound to the suite's provider is refused: no second user given (--second-user and --second-password-file; the lab profile allows everything)
            conformance: FAILED (2 passed, 1 failed, 1 skipped)
            """;

        var (checks, summary) = Conformance.ParseLines(output);

        checks.Should().HaveCount(4);
        checks[0].Should().Be(new Conformance.Check("C-01", "the DDHubServer object is under Objects, found by browse name", "pass", null, 12));
        checks[1].Should().Be(new Conformance.Check("C-02", "the nine methods are children of the object (as the old server declares them)", "pass", null, 7));
        checks[2].Should().Be(new Conformance.Check("C-03", "Inject answers for x: a ManifestInjectionResult, or BadInvalidArgument", "fail", "the answer had no provided variables", 5));
        checks[3].Should().Be(new Conformance.Check("C-13", "a user not bound to the suite's provider is refused", "skip", "no second user given (--second-user and --second-password-file; the lab profile allows everything)", null));
        summary.Should().Be("FAILED (2 passed, 1 failed, 1 skipped)");
    }

    [Fact]
    public void A_command_line_splits_on_spaces_with_quotes_kept_together()
    {
        Conformance.Split("dotnet \"C:/a folder/x.dll\"  --flag").Should().Equal("dotnet", "C:/a folder/x.dll", "--flag");
    }
}
