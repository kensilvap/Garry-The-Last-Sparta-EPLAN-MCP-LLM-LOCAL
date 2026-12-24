// Imitação mínima da API do EPLAN, com os mesmos nomes, para executar Gerry_EPLAN.cs de verdade.
// Reproduz as armadilhas conhecidas: propriedade vazia lança erro, membros redeclarados e versões com índice.
using System; using System.Collections.Generic; using System.Linq;
namespace Eplan.EplApi.Scripting { public class DeclareAction : Attribute { public DeclareAction(string n) { } } public class DeclareRegister : Attribute { } public class DeclareUnregister : Attribute { } }
namespace Eplan.EplApi.ApplicationFramework { public class ActionCallingContext { public Dictionary<string, string> P = new(); public bool GetParameter(string n, ref string v) { if (!P.TryGetValue(n, out var x)) return false; v = x; return true; } } }
namespace Eplan.EplApi.Base { public static class PathMap { public static string SubstitutePath(string s) => @"C:\Biblioteca\" + s.Trim('$', '(', ')'); } public class PointD { public PointD(double x, double y) { X = x; Y = y; } public double X { get; } public double Y { get; } } public class MultiLangString { public string S; public string GetAsString() => S; public void SetAsString(string s) { S = s.Contains('@') ? s : "??_??@" + s + ";"; } } }
namespace Eplan.EplApi.Gui { public class RibbonIcon { public string Svg; } public class RibbonBar { public static bool SemIcone; public static List<(string Texto, string Acao, string Svg)> Botoes = new(); public RibbonIcon AddIcon(string s) => SemIcone ? throw new Exception("sem ícone") : new() { Svg = s }; public object AddCommand(string t, string a, RibbonIcon i) { Botoes.Add((t, a, i.Svg)); return null; } public object AddCommand(string t, string a) { Botoes.Add((t, a, null)); return null; } public bool RemoveCommand(string a) => true; } }
namespace Eplan.EplApi.DataModel
{
    using Eplan.EplApi.Base;
    public class LockingStep : IDisposable { public static int Abertos; public LockingStep() { Abertos++; } public void Dispose() { Abertos--; } }
    public class UndoStep : IDisposable { public static int Desfeitos; public void SetUndoDescription(string s) { } public void DoUndo() { Desfeitos++; } public void DoUndo(bool b) { } public void Dispose() { } }
    public class UndoManager : IDisposable { public UndoStep CreateUndoStep() => new(); public void Dispose() { } }
    public class AnyPropertyId { public string N; public string AsString => N; }
    public class PropertyDefinition { public enum PropertyType { String, MultilangString, Long } public AnyPropertyId Id { get; set; } = new() { N = "1" }; public string Name { get; set; } = ""; public PropertyType Type { get; set; } public bool IsIndexed { get; set; } public bool IsReadOnly { get; set; } public bool IsInternal => false; public bool IsNamePart => false; }
    public class PropertyValue
    {
        public string V = ""; public bool Teimoso; public PropertyDefinition Definition { get; set; } = new(); public SortedDictionary<int, PropertyValue> I = new(); public int[] Indexes => I.Keys.ToArray(); public PropertyValue this[int i] { get => I[i]; set => I[i] = value; }
        public override string ToString() => V.Length == 0 ? throw new Exception("EmptyPropertyException") : V; public PropertyValue Set(string s) { if (!Teimoso) V = s; return this; } public PropertyValue Set(int i) => this;
        public MultiLangString ToMultiLangString() => V.Length == 0 ? throw new Exception("EmptyPropertyException") : new() { S = V }; public PropertyValue Set(MultiLangString m) => Set(m.S);
    }
    public class PropertyList { public PropertyValue this[int i] => null; public List<PropertyValue> E = new(); public PropertyValue[] ExistingValues => E.ToArray(); }
    public class ProjectPropertyList : PropertyList { }
    public class PagePropertyList : PropertyList { public PropertyValue PAGE_NOMINATIOMN { get; set; } = new(); public PropertyValue PAGE_FORMULAR { get; set; } = new(); public PropertyValue PAGE_FORMPLOT { get; set; } = new(); public PropertyValue PAGE_LASTMANUMODIFICATIONDATE { get; set; } = new(); public PropertyValue PAGE_LASTAUTOMODIFICATIONDATE { get; set; } = new(); }
    public class FunctionPropertyList : PropertyList { public PropertyValue FUNC_TEXT { get; set; } = new() { Definition = new() { Type = PropertyDefinition.PropertyType.MultilangString } }; }
    public class ArticleReferencePropertyList : PropertyList { public PropertyValue ARTICLEREF_PARTNO { get; set; } = new(); }
    public class StorableObject
    {
        public static Dictionary<string, StorableObject> Todos = new(); static int _n; readonly string _id;
        public StorableObject() { _id = "28/17/" + ++_n + "/0"; Todos[_id] = this; }
        public string ToStringIdentifier() => _id; public static StorableObject FromStringIdentifier(string s) => Todos.GetValueOrDefault(s); public static StorableObject FromStringIdentifier(string s, ushort d) => null;
        public bool IsValid { get; set; } = true; public Project Project => Project.Atual; public bool Travado; public void SmartLock() { Travado = true; } public PropertyList Properties => null;
    }
    public class Project : StorableObject { public new ProjectPropertyList Properties { get; } = new(); public static Project Atual; public string ProjectName { get; set; } = "Teste"; public string ProjectLinkFilePath { get; set; } = @"C:\P\Teste.elk"; public List<Page> L = new(); public List<Function> F = new(); public Page[] Pages => L.ToArray(); }
    public enum DocumentType { Circuit = 1, PartsList = 22 }
    public class Page : StorableObject { public string Name { get; set; } public string PageTypeName => "Esquema"; public DocumentType PageType { get; set; } = DocumentType.Circuit; public new PagePropertyList Properties { get; } = new(); public bool SemQuadro; public PointD Size => SemQuadro ? throw new Exception("sem quadro") : new(420, 297); public List<Graphics.GraphicalPlacement> G = new(); public Graphics.GraphicalPlacement[] AllGraphicalPlacements => G.ToArray(); }
    public class Placement : StorableObject { public Page Page { get; set; } public bool IsPlaced => Page != null; public virtual PointD Location { get; set; } = new(0, 0); public virtual void Remove() { if (!Travado) throw new Exception("LockingException"); IsValid = false; } public PointD[] GetBoundingBox() => new[] { new PointD(1, 2), new PointD(3, 4) }; }
    public class SymbolVariant { public string SymbolName { get; set; } }
    public class ArticleReference : StorableObject { public int Count { get; set; } = 1; public string VariantNr { get; set; } = ""; public new ArticleReferencePropertyList Properties { get; } = new(); }
    public class Function : Placement
    {
        public enum Categoria { Coil, Lamp } public string Name { get; set; } = ""; public bool IsMainFunction { get; set; } public bool CanHaveArticleData => true; public Categoria Category { get; set; } public SymbolVariant SymbolVariant { get; set; } = new() { SymbolName = "K" };
        public new FunctionPropertyList Properties { get; } = new(); public List<ArticleReference> A = new(); public ArticleReference[] ArticleReferences => A.ToArray();
        public ArticleReference AddArticleReference(string n) { var a = new ArticleReference(); a.Properties.ARTICLEREF_PARTNO.V = n; A.Add(a); return a; } public ArticleReference AddArticleReference(string n, string v, uint c) => null;
        public bool PecaFixa; public void RemoveArticleReference(ArticleReference a) { if (PecaFixa) throw new Exception("FixedDeviceException"); if (!Travado) throw new Exception("LockingException"); A.Remove(a); } public ArticleReference AddArticleReference(string n, string v, uint c, bool limpar) { var a = AddArticleReference(n); a.VariantNr = v; a.Count = (int)c; return a; }
    }
    public class FunctionsFilter { }
    public class DMObjectsFinder : IDisposable { readonly Project _p; public DMObjectsFinder(Project p) { _p = p; } public Function[] GetFunctions(FunctionsFilter f) => _p.F.ToArray(); public Function[] GetFunctions(FunctionsFilter f, bool b) => null; public void Dispose() { } }
}
namespace Eplan.EplApi.DataModel.Graphics
{
    using Eplan.EplApi.Base;
    public class GraphicalLayer { public string Name { get; set; } = "EPLAN100"; }
    public class GraphicalPlacement : Placement { public GraphicalLayer Layer { get; set; } = new(); public override void Remove() { base.Remove(); Page?.G.Remove(this); } }
    public class Line : GraphicalPlacement { public PointD StartPoint { get; set; } public PointD EndPoint { get; set; } }
    public class Text : GraphicalPlacement { public MultiLangString Contents { get; set; } public double Height { get; set; } = 2.5; }
    public class Arc : GraphicalPlacement { }
}
namespace Eplan.EplApi.MasterData
{
    public class MDPropertyValue { public string V; public override string ToString() => V; }
    public class MDPartsDatabaseItemPropertyList { public MDPropertyValue ARTICLE_TYPENR { get; set; } public MDPropertyValue ARTICLE_ORDERNR { get; set; } public MDPropertyValue ARTICLE_DESCR1 { get; set; } public MDPropertyValue ARTICLE_MANUFACTURER { get; set; } }
    public class MDPart { public string PartNr { get; set; } public string Variant { get; set; } = "1"; public MDPartsDatabaseItemPropertyList Properties { get; } = new(); }
    public class MDPartsDatabase : IDisposable { static MDPart P(string c, string t, string d) { var m = new MDPart { PartNr = c }; m.Properties.ARTICLE_TYPENR = new() { V = t }; m.Properties.ARTICLE_DESCR1 = new() { V = "pt_BR@" + d + ";" }; return m; } public MDPart[] Parts => new[] { P("WEG.MDW-C10", "MDW-C10", "Disjuntor 10A"), P("SIE.5SL6110-7", "5SL6 110-7", "Disjuntor"), P("SCH.LC1D09", "LC1D09", "Contator") }; public void Dispose() { } }
    public class MDPartsManagement { public MDPartsDatabase OpenDatabase() => new(); public MDPartsDatabase OpenDatabase(string s) => null; }
}
namespace Eplan.EplApi.HEServices { using Eplan.EplApi.DataModel; public class SelectionSet { public bool LockProjectByDefault { get; set; } = true; public Project GetCurrentProject(bool b) => Project.Atual; } public class Masterdata : IDisposable { public static int Atualizacoes; public void UpdateProject(Project p) { Atualizacoes++; } public void UpdateProject(string p) { } public void Dispose() { } } }
namespace Eplan.EplApi.EServices
{
    using Eplan.EplApi.DataModel; public enum Classification { Error, Warning, Note }
    public class ProjectMessage { public StorableObject O; public int GetId() => 7005; public string GetText() => "Ligação \"aberta\"\n\\ fim"; public Classification GetCategory() => Classification.Error; public bool GetDone() => false; public StorableObject GetObject1() => O; }
    public class PrjMessagesEnumerator { public Queue<ProjectMessage> Q = new(); public bool MoveNext() { if (Q.Count == 0) return false; CurrentProjectMessage = Q.Dequeue(); return true; } public ProjectMessage CurrentProjectMessage { get; private set; } }
    public class PrjMessagesCollection { public static List<ProjectMessage> M = new(); public PrjMessagesCollection(Project p) { } public PrjMessagesEnumerator GetPrjMsgEnumerator() => new() { Q = new(M) }; }
}
public static class Cenario
{
    public static void Montar()
    {
        var p = Eplan.EplApi.DataModel.Project.Atual = new();
        var pg = new Eplan.EplApi.DataModel.Page { Name = "=A1+Q1/10" }; pg.Properties.PAGE_NOMINATIOMN.V = "en_US@Pump;pt_BR@Comando das bombas;"; pg.Properties.PAGE_FORMPLOT.V = "APTA_A3";
        var semQuadro = new Eplan.EplApi.DataModel.Page { Name = "=A1+Q1/11", SemQuadro = true }; p.L.Add(pg); p.L.Add(semQuadro);
        p.F.Add(new() { Name = "=A1+Q1-K1", IsMainFunction = true, Page = pg, Location = new(10, 20) }); p.F.Add(new() { Name = "=A1+Q1-K2", IsMainFunction = true });
        pg.G.Add(new Eplan.EplApi.DataModel.Graphics.Line { Page = pg, StartPoint = new(1, 1), EndPoint = new(1.5, 9) });
        pg.G.Add(new Eplan.EplApi.DataModel.Graphics.Text { Page = pg, Location = new(5, 6), Contents = new() { S = "pt_BR@Olá \"mundo\";" } }); pg.G.Add(new Eplan.EplApi.DataModel.Graphics.Arc { Page = pg });
        p.F.Add(new() { Name = "=A1+Q1-F1", IsMainFunction = true, Page = pg }); p.F.Add(new() { Name = "=A1+Q1-F2", IsMainFunction = true, Page = pg });
        foreach (var f in p.F.Skip(2)) { f.AddArticleReference("SIE.5SL6110-7").Count = 2; f.AddArticleReference("ACESSORIO"); f.A[0].Properties.ARTICLEREF_PARTNO.V = "SIE.5SL6110-7"; }
        var multi = Eplan.EplApi.DataModel.PropertyDefinition.PropertyType.MultilangString;
        p.Properties.E.Add(new() { V = "DES-01", Definition = new() { Id = new() { N = "10013" }, Name = "Número" } });
        p.Properties.E.Add(new() { V = "pt_BR@Painel DES-01;en_US@Panel DES-01;", Definition = new() { Id = new() { N = "40045" }, Name = "Cliente", Type = multi } });
        p.Properties.E.Add(new() { V = "DES-01", Definition = new() { Id = new() { N = "10000" }, Name = "Projeto", IsReadOnly = true } });
        p.Properties.E.Add(new() { V = "", Definition = new() { Id = new() { N = "10014" }, Name = "Vazia" } });
        var campos = new Eplan.EplApi.DataModel.PropertyValue { Definition = new() { Id = new() { N = "10901" }, Name = "Campo", Type = multi, IsIndexed = true } }; campos[10] = new() { V = "??_??@x DES-01;", Definition = campos.Definition }; p.Properties.E.Add(campos);
        p.F[0].Properties.FUNC_TEXT.V = "";
        Eplan.EplApi.EServices.PrjMessagesCollection.M.Clear(); Eplan.EplApi.EServices.PrjMessagesCollection.M.Add(new() { O = p.F[0] });
        Eplan.EplApi.DataModel.UndoStep.Desfeitos = 0;
    }
    public static void Teimosia() { Eplan.EplApi.DataModel.Project.Atual.F[0].Properties.FUNC_TEXT.Teimoso = true; }
    public static void PecaFixa() { Eplan.EplApi.DataModel.Project.Atual.F[3].PecaFixa = true; }
    public static string Quantidades => string.Join(",", Eplan.EplApi.DataModel.Project.Atual.F.SelectMany(f => f.A).Select(a => a.Count));
    public static void SemProjeto() { Eplan.EplApi.DataModel.Project.Atual = null; }
    public static void TrocarProjeto() { Eplan.EplApi.DataModel.Project.Atual.ProjectLinkFilePath = @"C:\P\Outro.elk"; }
    public static int Desfeitos => Eplan.EplApi.DataModel.UndoStep.Desfeitos;
    public static int TravasAbertas => Eplan.EplApi.DataModel.LockingStep.Abertos;
}
