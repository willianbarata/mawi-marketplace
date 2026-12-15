using System.Reflection;
using NetArchTest.Rules;
using Shouldly;

namespace Mawi.Market.ArchitectureTests;

/// <summary>Regras de dependência (docs/10-arquitetura.md §3 e ADR-001).</summary>
public sealed class ArchitectureTests
{
    private static readonly Assembly[] MarketAssemblies = LoadMarketAssemblies();

    public static TheoryData<string> Modules()
    {
        var data = new TheoryData<string>();
        foreach (var name in MarketAssemblies.Select(a => a.GetName().Name!).Where(n => n.StartsWith("Mawi.Market.Modules.", StringComparison.Ordinal))
                     .Select(n => n.Split('.')[3]).Distinct())
        {
            data.Add(name);
        }

        return data;
    }

    [Fact]
    public void Nenhum_assembly_do_marketplace_referencia_o_MAWI_Gestao()
    {
        foreach (var assembly in MarketAssemblies)
        {
            assembly.GetReferencedAssemblies()
                .Where(r => r.Name is { } n && n.StartsWith("Mawi.", StringComparison.Ordinal) && !n.StartsWith("Mawi.Market.", StringComparison.Ordinal))
                .ShouldBeEmpty($"{assembly.GetName().Name} referencia um projeto do MAWI Gestão (ADR-001).");
        }
    }

    [Theory]
    [MemberData(nameof(Modules))]
    public void Dominio_nao_depende_de_aplicacao_nem_infraestrutura(string module)
    {
        var domain = Find($"Mawi.Market.Modules.{module}.Domain");
        var result = Types.InAssembly(domain)
            .ShouldNot()
            .HaveDependencyOnAny("Mawi.Market.Application", "Mawi.Market.Infrastructure", "Mawi.Market.Web", "Microsoft.EntityFrameworkCore", "Microsoft.AspNetCore")
            .GetResult();
        result.IsSuccessful.ShouldBeTrue(string.Join(", ", result.FailingTypeNames ?? []));
    }

    [Theory]
    [MemberData(nameof(Modules))]
    public void Modulo_so_referencia_Contracts_de_outro_modulo(string module)
    {
        var others = MarketAssemblies
            .Select(a => a.GetName().Name!)
            .Where(n => n.StartsWith("Mawi.Market.Modules.", StringComparison.Ordinal) && n.Split('.')[3] != module && !n.EndsWith(".Contracts", StringComparison.Ordinal))
            .ToArray();
        if (others.Length == 0)
        {
            return;
        }

        foreach (var assembly in MarketAssemblies.Where(a => a.GetName().Name!.StartsWith($"Mawi.Market.Modules.{module}.", StringComparison.Ordinal)))
        {
            var result = Types.InAssembly(assembly).ShouldNot().HaveDependencyOnAny(others).GetResult();
            result.IsSuccessful.ShouldBeTrue(string.Join(", ", result.FailingTypeNames ?? []));
        }
    }

    [Theory]
    [MemberData(nameof(Modules))]
    public void Handlers_sao_internos_e_selados(string module)
    {
        var application = Find($"Mawi.Market.Modules.{module}.Application");
        var handlers = application.GetTypes()
            .Where(t => t.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition().Name.StartsWith("IRequestHandler", StringComparison.Ordinal)))
            .ToList();
        handlers.ShouldAllBe(t => t.IsSealed && !t.IsPublic);
    }

    private static Assembly Find(string name) => MarketAssemblies.Single(a => a.GetName().Name == name);

    private static Assembly[] LoadMarketAssemblies()
    {
        var dir = AppContext.BaseDirectory;
        return Directory.GetFiles(dir, "Mawi.Market.*.dll")
            .Where(f => !Path.GetFileName(f).Contains("Tests", StringComparison.Ordinal))
            .Select(f => Assembly.LoadFrom(f))
            .ToArray();
    }
}
