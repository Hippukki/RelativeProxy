using System;
using System.Collections.Generic;
using System.Linq;

namespace RelativeProxy
{
    // One ordered draft is shared by the two lists. A draft can be temporarily
    // invalid, for example after removing the last proxy rule in inclusion mode.
    internal sealed class RouteEditor
    {
        readonly List<RouteEntry> entries;

        public readonly RoutePage Proxy = new RoutePage();
        public readonly RoutePage Direct = new RoutePage();
        public bool DefaultProxy { get; set; }

        public RouteEditor(TrafficPlan original)
        {
            entries = original.Items.ToList();
            DefaultProxy = original.DefaultProxy;
            RefreshPages();
        }

        public TrafficPlan BuildPlan() => new TrafficPlan(DefaultProxy, entries);

        public bool TryAdd(RouteEntry rule, Func<bool> confirmMove)
        {
            var existing = entries.FirstOrDefault(entry => entry.Key == rule.Key);
            if (existing != null)
            {
                if (existing.Proxy == rule.Proxy)
                    throw new DisplayError("Правило уже есть в этом списке.");

                if (!confirmMove())
                    return false;

                entries.Remove(existing);
            }
            else if (entries.Count >= TrafficPlan.Limit)
            {
                throw new DisplayError("Для обоих списков действует общий лимит в 128 правил.");
            }

            InsertFirst(rule);
            return true;
        }

        public void Move(RouteEntry entry)
        {
            if (entries.Remove(entry))
                InsertFirst(entry.Move());
        }

        public void Remove(RouteEntry entry)
        {
            if (entries.Remove(entry))
                RefreshPages();
        }

        void InsertFirst(RouteEntry entry)
        {
            entries.Insert(0, entry);
            var destination = entry.Proxy ? Proxy : Direct;
            destination.SelectPage(0);
            RefreshPages();
        }

        void RefreshPages()
        {
            Proxy.Update(entries.Where(entry => entry.Proxy));
            Direct.Update(entries.Where(entry => !entry.Proxy));
        }
    }

    internal sealed class RoutePage
    {
        public const int Size = 5;
        RouteEntry[] entries = Array.Empty<RouteEntry>();

        public int Count => entries.Length;
        public int PageCount => (Count + Size - 1) / Size;
        public int PageIndex { get; private set; }
        public bool HasPrevious => PageIndex > 0;
        public bool HasNext => PageIndex + 1 < PageCount;

        public RouteEntry EntryAt(int row)
        {
            if (row < 0 || row >= Size)
                return null;

            return entries.ElementAtOrDefault(PageIndex * Size + row);
        }

        public void SelectPage(int index)
        {
            PageIndex = Math.Max(0, Math.Min(index, PageCount - 1));
        }

        internal void Update(IEnumerable<RouteEntry> rules)
        {
            entries = rules.ToArray();
            SelectPage(PageIndex);
        }
    }
}
