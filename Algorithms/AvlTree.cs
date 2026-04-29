using System;
using System.Collections.Generic;

namespace MyBlazorApp.Algorithms
{
    /// <summary>
    /// Self-balancing binary search tree (AVL) used for predictable O(log n) retrieval.
    /// </summary>
    public sealed class AvlTree<TKey, TValue> where TKey : notnull
    {
        private sealed class Node
        {
            public required TKey Key { get; init; }
            public required TValue Value { get; set; }
            public Node? Left { get; set; }
            public Node? Right { get; set; }
            public int Height { get; set; } = 1;
        }

        private readonly IComparer<TKey> _comparer;
        private Node? _root;

        public AvlTree(IComparer<TKey>? comparer = null)
        {
            _comparer = comparer ?? Comparer<TKey>.Default;
        }

        public int Count { get; private set; }

        public void InsertOrUpdate(TKey key, TValue value)
        {
            var inserted = false;
            _root = InsertOrUpdate(_root, key, value, ref inserted);
            if (inserted)
            {
                Count++;
            }
        }

        public bool TryGetValue(TKey key, out TValue? value)
        {
            var node = _root;
            while (node != null)
            {
                var cmp = _comparer.Compare(key, node.Key);
                if (cmp == 0)
                {
                    value = node.Value;
                    return true;
                }

                node = cmp < 0 ? node.Left : node.Right;
            }

            value = default;
            return false;
        }

        private Node InsertOrUpdate(Node? node, TKey key, TValue value, ref bool inserted)
        {
            if (node == null)
            {
                inserted = true;
                return new Node
                {
                    Key = key,
                    Value = value
                };
            }

            var cmp = _comparer.Compare(key, node.Key);
            if (cmp < 0)
            {
                node.Left = InsertOrUpdate(node.Left, key, value, ref inserted);
            }
            else if (cmp > 0)
            {
                node.Right = InsertOrUpdate(node.Right, key, value, ref inserted);
            }
            else
            {
                node.Value = value;
                return node;
            }

            UpdateHeight(node);
            return Rebalance(node);
        }

        private static int Height(Node? node) => node?.Height ?? 0;

        private static void UpdateHeight(Node node)
        {
            node.Height = 1 + Math.Max(Height(node.Left), Height(node.Right));
        }

        private static int BalanceFactor(Node node)
        {
            return Height(node.Left) - Height(node.Right);
        }

        private static Node RotateRight(Node y)
        {
            var x = y.Left!;
            var t2 = x.Right;

            x.Right = y;
            y.Left = t2;

            UpdateHeight(y);
            UpdateHeight(x);
            return x;
        }

        private static Node RotateLeft(Node x)
        {
            var y = x.Right!;
            var t2 = y.Left;

            y.Left = x;
            x.Right = t2;

            UpdateHeight(x);
            UpdateHeight(y);
            return y;
        }

        private static Node Rebalance(Node node)
        {
            var balance = BalanceFactor(node);

            if (balance > 1)
            {
                if (BalanceFactor(node.Left!) < 0)
                {
                    node.Left = RotateLeft(node.Left!);
                }

                return RotateRight(node);
            }

            if (balance < -1)
            {
                if (BalanceFactor(node.Right!) > 0)
                {
                    node.Right = RotateRight(node.Right!);
                }

                return RotateLeft(node);
            }

            return node;
        }
    }
}
