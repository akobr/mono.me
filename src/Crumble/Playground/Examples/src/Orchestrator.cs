namespace _42.Crumble.Playground.Examples;

public class Orchestrator(IFlowClient flow)
{
    [Crumb]
    public List<InputData> GetInputData()
    {
        return new List<InputData>()
        {
            new InputData { Key = "Name", value = "World" },
            new InputData { Key = "Greeting", value = "Hello" }
        };
    }

    [Crumb]
    public string GenerateGreeting(List<InputData> inputData)
    {
        var name = inputData.FirstOrDefault(x => x.Key == "Name")?.value ?? "World";
        var greeting = inputData.FirstOrDefault(x => x.Key == "Greeting")?.value ?? "Hello";
        return $"{greeting}, {name}!";
    }

    [Crumb]
    public async Task Orchestrate()
    {
        var data = await flow.ExecuteCrumbAsync<List<InputData>>(GetInputData);
        await flow.ExecuteCrumbAsync<List<InputData>, string>(GenerateGreeting, data);
    }

    [GenerateSerializer]
    public class InputData
    {
        [Id(0)]
        public string Key { get; set; }

        [Id(1)]
        public string value { get; set; }
    }
}
