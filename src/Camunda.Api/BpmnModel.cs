using System.Xml.Linq;

namespace Camunda.Api;

public sealed record FormOption(string Id, string? Name);
public sealed record FormConstraint(string Name, string? Config);

/// <summary>Statická deklarace camunda:formField. Výrazy ve výchozích hodnotách se nevyhodnocují.</summary>
public sealed record FormField(string Id, string Label, string Type, string? DefaultValue,
    IReadOnlyList<FormOption> Options, IReadOnlyList<FormConstraint> Constraints)
{
    public bool Required => Constraints.Any(c => c.Name == "required" && c.Config == "true");
}

/// <summary>Prvek BPMN s identifikátorem. U sequenceFlow jsou dostupné oba konce a podmínka.</summary>
public sealed record BpmnElement(string Id, string Type, string? Name, string? ParentId,
    string? SourceRef, string? TargetRef, string? Condition, string? DefaultFlow,
    string? AttachedToRef, string? Topic, string? FormKey, IReadOnlyList<FormField> Fields);

/// <summary>Statický pohled na jeden proces. Pro další rozšíření BPMN použijte GetBpmnAsync.</summary>
public sealed record BpmnModel(string Key, IReadOnlyList<BpmnElement> Elements)
{
    private static readonly XNamespace Bpmn = "http://www.omg.org/spec/BPMN/20100524/MODEL";
    private static readonly XNamespace Camunda = "http://camunda.org/schema/1.0/bpmn";

    public static BpmnModel Parse(string xml, string processKey)
    {
        var scope = XDocument.Parse(xml).Descendants(Bpmn + "process")
            .Single(p => (string?)p.Attribute("id") == processKey);
        var elements = scope.Descendants()
            .Where(e => e.Name.Namespace == Bpmn && e.Attribute("id") != null)
            .Select(e => new BpmnElement((string)e.Attribute("id")!, e.Name.LocalName,
                (string?)e.Attribute("name"), (string?)e.Parent?.Attribute("id"),
                (string?)e.Attribute("sourceRef"), (string?)e.Attribute("targetRef"),
                (string?)e.Element(Bpmn + "conditionExpression"), (string?)e.Attribute("default"),
                (string?)e.Attribute("attachedToRef"), (string?)e.Attribute(Camunda + "topic"),
                (string?)e.Attribute(Camunda + "formKey"), Fields(e)))
            .ToArray();
        return new(processKey, elements);
    }

    /// <summary>Bez activityId vybere počáteční událost přímo v procesu.</summary>
    public static IReadOnlyList<FormField> ReadFields(string xml, string? activityId, string? processKey = null)
    {
        var document = XDocument.Parse(xml);
        var scope = processKey is null ? document.Root! : document.Descendants(Bpmn + "process")
            .Single(p => (string?)p.Attribute("id") == processKey);
        var starts = scope.Name == Bpmn + "process" ? scope.Elements(Bpmn + "startEvent") : scope.Descendants(Bpmn + "startEvent");
        var activity = activityId is null ? starts.FirstOrDefault()
            : scope.Descendants().FirstOrDefault(e => e.Name.Namespace == Bpmn && (string?)e.Attribute("id") == activityId);
        return activity is null ? [] : Fields(activity);
    }

    private static FormField[] Fields(XElement activity) =>
        activity.Elements(Bpmn + "extensionElements").Elements(Camunda + "formData").Elements(Camunda + "formField")
            .Select(f => new FormField((string)f.Attribute("id")!,
                (string?)f.Attribute("label") ?? (string)f.Attribute("id")!,
                (string?)f.Attribute("type") ?? "String", (string?)f.Attribute("defaultValue"),
                f.Elements(Camunda + "value").Select(v =>
                    new FormOption((string)v.Attribute("id")!, (string?)v.Attribute("name"))).ToArray(),
                f.Elements(Camunda + "validation").Elements(Camunda + "constraint").Select(c =>
                    new FormConstraint((string)c.Attribute("name")!, (string?)c.Attribute("config"))).ToArray()))
            .ToArray();
}
