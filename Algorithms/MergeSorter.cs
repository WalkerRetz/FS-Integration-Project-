using System;
using System.Collections.Generic;

namespace MyBlazorApp.Algorithms
{
    /// <summary>
    /// Stable O(n log n) merge sort implementation for predictable performance.
    /// </summary>
    public static class MergeSorter
    {
        public static List<T> Sort<T>(IReadOnlyList<T> input, Comparison<T> comparison)
        {
            ArgumentNullException.ThrowIfNull(input);
            ArgumentNullException.ThrowIfNull(comparison);

            if (input.Count <= 1)
            {
                return new List<T>(input);
            }

            var buffer = new T[input.Count];
            var result = new T[input.Count];

            for (var i = 0; i < input.Count; i++)
            {
                result[i] = input[i];
            }

            MergeSort(result, buffer, 0, input.Count, comparison);
            return new List<T>(result);
        }

        private static void MergeSort<T>(T[] array, T[] buffer, int start, int end, Comparison<T> comparison)
        {
            if (end - start <= 1)
            {
                return;
            }

            var middle = start + (end - start) / 2;
            MergeSort(array, buffer, start, middle, comparison);
            MergeSort(array, buffer, middle, end, comparison);

            var left = start;
            var right = middle;
            var index = start;

            while (left < middle && right < end)
            {
                if (comparison(array[left], array[right]) <= 0)
                {
                    buffer[index++] = array[left++];
                }
                else
                {
                    buffer[index++] = array[right++];
                }
            }

            while (left < middle)
            {
                buffer[index++] = array[left++];
            }

            while (right < end)
            {
                buffer[index++] = array[right++];
            }

            for (var i = start; i < end; i++)
            {
                array[i] = buffer[i];
            }
        }
    }
}
