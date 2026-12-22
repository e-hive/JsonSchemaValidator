using System.Text.Json;

namespace JsonSchemaValidator;

/// <summary>
/// One node of the output tree that evaluation builds for the Detailed and Verbose formats: the result for one schema applied at
/// one place in the instance, or for one keyword of an object schema at one place. Section 12.4.3 of the Core standard calls each
/// entry of the tree a node. The tree is the Verbose tree. <see cref="ToVerboseUnits"/> turns it into output units, and
/// <see cref="ToDetailedUnits"/> condenses it first. Neither uses recursion, so a deep tree does not exhaust the stack.
/// </summary>
internal sealed class OutputNode
{
    private List<OutputNode>? nestedResults;

    public OutputNode(string keywordLocation, string absoluteKeywordLocation, string instanceLocation)
    {
        KeywordLocation = keywordLocation;
        AbsoluteKeywordLocation = absoluteKeywordLocation;
        InstanceLocation = instanceLocation;
    }

    public string KeywordLocation { get; }

    public string AbsoluteKeywordLocation { get; }

    public string InstanceLocation { get; }

    public bool Valid { get; set; }

    /// <summary>The message, on a failed node that stands for a keyword or for the boolean schema <c>false</c>.</summary>
    public string? Error { get; set; }

    /// <summary>The annotation the keyword produced at this place, whether or not it is retained.</summary>
    public JsonElement? Annotation { get; set; }

    /// <summary>
    /// Whether a failed nested result of this node is part of why the node failed. It is <see langword="false"/> for <c>not</c>,
    /// <c>if</c>, <c>contains</c>, draft-03 <c>disallow</c>, and a keyword such as <c>oneOf</c> or <c>anyOf</c> after the
    /// failures of its branches stopped counting. These are the nodes whose failed nested results Basic output leaves out, and the
    /// Detailed format does not choose them.
    /// </summary>
    public bool FailedNestedResultsAreReasons { get; set; } = true;

    /// <summary>The nodes under this one: for a schema, its keywords, and for a keyword, the schemas it applied.</summary>
    public IReadOnlyList<OutputNode> NestedResults => nestedResults is null ? [] : nestedResults;

    public void AddNestedResult(OutputNode node)
    {
        (nestedResults ??= []).Add(node);
    }

    /// <summary>
    /// Takes into this keyword node the node of the next keyword the compiler built from the same member of the schema object, such
    /// as the two keywords of <c>dependencies</c> or of draft-03 <c>properties</c>, and removes that node from the schema
    /// node. So the member has one node, as every other member has. Its result passes only when both keywords passed, its
    /// message is the one of the keyword that failed, its annotation is the one of the keyword that produced one, and its nested
    /// results are those of both. The caller does not merge two keywords that both failed: each then has a message of its own, and
    /// Basic output has a unit for each.
    /// </summary>
    /// <param name="schemaNode">The schema node both keyword nodes are in. <paramref name="other"/> is its last nested result.</param>
    /// <param name="other">The node of the second keyword, already given its result.</param>
    /// <exception cref="InvalidOperationException">The two nodes cannot be one: a fault in the library.</exception>
    public void TakeInKeywordOfSameMember(OutputNode schemaNode, OutputNode other)
    {
        if ((!Valid && !other.Valid)
            || (Annotation is not null && other.Annotation is not null)
            || other.AbsoluteKeywordLocation != AbsoluteKeywordLocation
            || other.InstanceLocation != InstanceLocation
            || schemaNode.nestedResults is not { Count: > 0 } siblings
            || siblings[^1] != other)
        {
            throw new InvalidOperationException(
                $"The two keywords at '{AbsoluteKeywordLocation}' cannot be one node in the output tree. This is a fault in the library.");
        }

        siblings.RemoveAt(siblings.Count - 1);
        Valid &= other.Valid;
        Error ??= other.Error;
        Annotation ??= other.Annotation;
        FailedNestedResultsAreReasons &= other.FailedNestedResultsAreReasons;
        foreach (OutputNode node in other.NestedResults)
        {
            AddNestedResult(node);
        }
    }

    /// <summary>This node as one output unit with no nested results.</summary>
    public OutputUnit ToUnit()
    {
        return new OutputUnit(Valid, KeywordLocation, AbsoluteKeywordLocation, InstanceLocation, Error, Annotation, [], []);
    }

    /// <summary>
    /// The Verbose output for the nested results of the root: one unit for each node under it, with every node below.
    /// Section 12.4.4 of the Core standard.
    /// </summary>
    public static OutputUnit[] ToVerboseUnits(OutputNode root)
    {
        return Convert(root, static (_, _) => true, static (node, nested) => MakeUnit(node, node.Annotation, nested));
    }

    /// <summary>
    /// The Detailed output for the nested results of the root. Section 12.4.3 of the Core standard does not say which results the
    /// tree holds, and its rule that nodes with no children are removed would, word for word, remove every leaf. The library reads
    /// it as follows. When the root failed, the failed nested results of each chosen node are chosen, except where
    /// <see cref="FailedNestedResultsAreReasons"/> is <see langword="false"/>, and no annotation is kept. When it passed, the
    /// passing nested results are chosen. Then each chosen node is condensed after the nodes under it: one with no nested results,
    /// no message and no annotation is removed, and one with exactly one nested result and no annotation is replaced by it.
    /// </summary>
    public static OutputUnit[] ToDetailedUnits(OutputNode root, bool rootValid)
    {
        return Convert(
            root,
            (parent, child) => rootValid ? child.Valid : !child.Valid && parent.FailedNestedResultsAreReasons,
            (node, nested) =>
            {
                JsonElement? annotation = rootValid ? node.Annotation : null;
                if (nested.Count == 0 && node.Error is null && annotation is null)
                {
                    return null;
                }

                if (nested.Count == 1 && annotation is null)
                {
                    return nested[0];
                }

                return MakeUnit(node, annotation, nested);
            });
    }

    private static OutputUnit MakeUnit(OutputNode node, JsonElement? annotation, List<OutputUnit> nested)
    {
        OutputUnit[] nestedUnits = nested.Count == 0 ? [] : nested.ToArray();
        return new OutputUnit(
            node.Valid,
            node.KeywordLocation,
            node.AbsoluteKeywordLocation,
            node.InstanceLocation,
            node.Error,
            annotation,
            node.Valid ? [] : nestedUnits,
            node.Valid ? nestedUnits : []);
    }

    /// <summary>
    /// Visits the chosen nodes under the root after the nodes under each, with a stack of its own, and makes the units of each
    /// from the units of the chosen nodes under it. <paramref name="makeUnit"/> returns <see langword="null"/> to remove a node.
    /// </summary>
    private static OutputUnit[] Convert(OutputNode root, Func<OutputNode, OutputNode, bool> isChosen, Func<OutputNode, List<OutputUnit>, OutputUnit?> makeUnit)
    {
        Frame rootFrame = new(root);
        Stack<Frame> stack = new();
        stack.Push(rootFrame);
        while (stack.Count > 0)
        {
            Frame frame = stack.Peek();
            IReadOnlyList<OutputNode> nested = frame.Node.NestedResults;
            if (frame.NextNestedResult < nested.Count)
            {
                OutputNode child = nested[frame.NextNestedResult++];
                if (isChosen(frame.Node, child))
                {
                    stack.Push(new Frame(child));
                }

                continue;
            }

            stack.Pop();
            if (frame == rootFrame)
            {
                break;
            }

            if (makeUnit(frame.Node, frame.Units) is OutputUnit unit)
            {
                stack.Peek().Units.Add(unit);
            }
        }

        return rootFrame.Units.ToArray();
    }

    private sealed class Frame(OutputNode node)
    {
        public OutputNode Node { get; } = node;

        public int NextNestedResult { get; set; }

        public List<OutputUnit> Units { get; } = [];
    }
}
