namespace SmartX.Core
{
    public class DeploymentNode
    {
        public string NodeName { get; set; } = string.Empty;
        public bool IsActive { get; set; }
        public List<DeploymentNode> SubNodes { get; set; } = new();
    }

    public class TreeValidator
    {
        // Recursive algorithm for multi-tier network deployment validation
        public bool ValidateDeploymentTree(DeploymentNode? node)
        {
            if (node == null) return false;
            if (!node.IsActive) return false;

            foreach (var subNode in node.SubNodes)
            {
                if (!ValidateDeploymentTree(subNode))
                {
                    return false;
                }
            }
            return true;
        }
    }
}