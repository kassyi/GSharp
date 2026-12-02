namespace Cases;

public sealed class First
{
    private readonly List<int> _items;
    private int _size;

    public First(List<int> source, int capacity)
    {
        _items = new List<int>(capacity);
        foreach (var entry in source)
        {
            if (entry > 0)
            {
                _items.Add(entry);
            }
        }

        _size = _items.Count;
    }

    public int Doubled
    {
        get
        {
            var sum = 0;
            foreach (var item in _items)
            {
                if (item > 0)
                {
                    sum += item * 2;
                }
            }

            return sum;
        }
    }

    public int Run(int seed)
    {
        int Step(int[] data, int bound)
        {
            var count = 0;
            foreach (var cell in data)
            {
                if (cell > bound)
                {
                    count += cell - bound;
                }
            }

            return count;
        }

        return Step(new[] { seed }, 1);
    }
}

public sealed class Second
{
    private readonly List<int> _items;
    private int _size;

    public Second(List<int> input, int length)
    {
        _items = new List<int>(length);
        foreach (var value in input)
        {
            if (value > 0)
            {
                _items.Add(value);
            }
        }

        _size = _items.Count;
    }

    public int Twice
    {
        get
        {
            var total = 0;
            foreach (var element in _items)
            {
                if (element > 0)
                {
                    total += element * 2;
                }
            }

            return total;
        }
    }

    public int Execute(int start)
    {
        int Advance(int[] cells, int limit)
        {
            var amount = 0;
            foreach (var slot in cells)
            {
                if (slot > limit)
                {
                    amount += slot - limit;
                }
            }

            return amount;
        }

        return Advance(new[] { start }, 7);
    }
}
