using Barotrauma;
using Barotrauma.Items.Components;

namespace CrewExpanded.Core;

/// <summary>A place to put an item: a container, or one slot of it.</summary>
/// <param name="Index">The slot, or <c>null</c> for any slot of the container.</param>
public sealed record ContainerSlot(ItemContainer Container, int? Index)
{
    public Item Item => Container.Item;

    public IEnumerable<Item> GetContents()
    {
        return Index is int index ? Container.Inventory.GetItemsAt(index) : Container.Inventory.AllItems;
    }

    public bool Contains(Item item)
    {
        return item.ParentInventory == Container.Inventory && (Index is not int index || Container.Inventory.IsInSlot(item, index));
    }

    /// <summary>Whether the item is allowed in here at all (ignores what is in the way).</summary>
    public bool Accepts(Item item)
    {
        return Index is int index ? Container.CanBeContained(item, index) : Container.CanBeContained(item);
    }

    /// <summary>Whether the item fits right now.</summary>
    public bool CanPutNow(Item item)
    {
        return Index is int index ? Container.Inventory.CanBePutInSlot(item, index) : Container.Inventory.CanBePut(item);
    }

    /// <summary>How many slots could take the item right now.</summary>
    public int FreeSlotsFor(Item item)
    {
        if (Index is int index) { return Container.Inventory.CanBePutInSlot(item, index) ? 1 : 0; }
        int free = 0;
        for (int i = 0; i < Container.Inventory.Capacity; i++)
        {
            if (Container.Inventory.CanBePutInSlot(item, i)) { free++; }
        }
        return free;
    }

    public bool TryPut(Item item, Character user)
    {
        return Index is int index
            ? Container.Inventory.TryPutItem(item, index, allowSwapping: false, allowCombine: false, user: user)
            : Container.Inventory.TryPutItem(item, user: user);
    }
}
