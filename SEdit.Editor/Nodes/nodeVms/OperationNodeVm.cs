using SEdit.Core;
using System;
using System.Collections.Generic;
using System.Text;

namespace SEdit.Editor.Nodes.nodeVms
{
    public sealed class OperationNodeVm : NodeVm
    {
        protected override bool HasExecInput => false;

        protected override IEnumerable<string> ValueInputs(Node node)
            => node is LogicNode { Operation: "Not" } ? ["A"] : ["A", "B"];

        public override void AddOutputs(Node node, Func<Node, string> linkId)
        {
            AddValueOutput("data:Value", "Value", GraphEditor.OutputType(node)!.Value);
        }
    }
}
