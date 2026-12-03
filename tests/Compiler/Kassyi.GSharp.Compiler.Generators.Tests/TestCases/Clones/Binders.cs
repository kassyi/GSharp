namespace Cases;

public static class First
{
    public static int Probe(object source, string text)
    {
        var result = 0;
        if (source is Item item && int.TryParse(text, out var parsed))
        {
            result += item.Size + parsed;
        }

        for (var index = 0; index < result; index++)
        {
            result += Step(index);
        }

        try
        {
            Run(result);
        }
        catch (Exception error)
        {
            Log(error);
        }

        int Step(int offset) => offset * 2 + result;
        return result;
    }
}

public static class Second
{
    public static int Probe(object origin, string content)
    {
        var outcome = 0;
        if (origin is Item entry && int.TryParse(content, out var number))
        {
            outcome += entry.Size + number;
        }

        for (var counter = 0; counter < outcome; counter++)
        {
            outcome += Step(counter);
        }

        try
        {
            Run(outcome);
        }
        catch (Exception failure)
        {
            Log(failure);
        }

        int Step(int distance) => distance * 2 + outcome;
        return outcome;
    }
}
