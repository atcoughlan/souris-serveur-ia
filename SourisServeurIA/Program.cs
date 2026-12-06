using SourisServeurIA;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

// Serveur -> IA JSON
public class FromServer
{
    public int MapId { get; set; }
    public List<Mouse> Mice { get; set; }
    public List<MapObject> Objects { get; set; }
}

public class Mouse
{
    public int Id { get; set; }
    public MouseState State { get; set; }
    public Position Position { get; set; }
    public ContextualState? ContextualState { get; set; }
    public AiAlgorithm AiAlgorithm { get; set; }
    public Orientation Orientation { get; set; }
    public Position NextPosition { get; set; }
    public int? CheeseEatenId { get; set; }
}

public class MouseState
{
    public int Hunger { get; set; }
    public int Sanity { get; set; }
    public bool Alive { get; set; }
}

public class Position
{
    public int X { get; set; }
    public int Y { get; set; }
}

public class ContextualState
{
    public bool Fight { get; set; }
}

public enum AiAlgorithm : int
{
    Random = 0,
    RightWall = 1
}

public enum Orientation : int
{
    Up = 0,
    Right = 1,
    Down = 2,
    Left = 3
}

public class MapObject
{
    public int Id { get; set; }
    public ObjectType Type { get; set; }
    public ObjectState State { get; set; }
    public Position Position { get; set; }
}

public class ObjectState
{
    public bool Eaten { get; set; }
}

public enum ObjectType : int
{
    Cheese = 0,
}
// ~~ Serveur -> IA JSON

// IA -> Serveur JSON
public class ToServer
{
    public List<Decision> Decisions { get; set; }
}

public class Decision
{
    public int MouseId { get; set; }
    public List<Action> Actions { get; set; }
}

public enum ActionType : int
{
    Move = 0,
    EatCheese = 1,
    Fight = 2
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "ignore")]
[JsonDerivedType(typeof(InteractAction), "interactAction")]
[JsonDerivedType(typeof(MoveAction), "moveAction")]
public abstract class Action
{
    public ActionType ActionType { get; set; }
}

public class InteractAction : Action
{
    public int ObjectId { get; set; }
}

public class MoveAction : Action
{
    public Position Position { get; set; }
}
// ~~ IA -> Serveur JSON

class Program
{
    static void Main()
    {
        // remplacer par appeler fonction avec path en argument
        string mapFilePath = "../../../maze123.json";
        string mapJsonString = File.ReadAllText(mapFilePath);

        // TODO: load the map first. The test ServeurToIA.json doesn't fit the server data for testing.
        // string mapJsonString = HttpMiniClient.GetRawStringAsync("http://127.0.0.1:5000/").GetAwaiter().GetResult();
        // List<Map> maps = JsonSerializer.Deserialize<List<Map>>(mapJsonString, options);

        string fromServerFilePath = "../../../ServeurToIA.json";
        string fromServerString = File.ReadAllText(fromServerFilePath);

        var options = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        };

        Map map = JsonSerializer.Deserialize<Map>(mapJsonString, options);

        FromServer fromServer = JsonSerializer.Deserialize<FromServer>(fromServerString, options);

        foreach (Mouse mouse in fromServer.Mice)
        {
            switch (mouse.AiAlgorithm)
            {
                case AiAlgorithm.Random:
                    FindNextPositionRandom(mouse, map);
                    break;

                case AiAlgorithm.RightWall:
                    FindNextPositionRightWall(mouse, map);
                    break;
            }
        }

        HandleCollisions(fromServer.Mice);

        HandleCheese(fromServer.Mice, fromServer.Objects);

        MakeDecisions(fromServer.Mice);
    }

    static private void FindNextPositionRandom(Mouse mouse, Map map)
    {
        List<int> availableIndexes = new();
        int width = map.GridConfig.Width;
        int mouseIndex = mouse.Position.X + mouse.Position.Y * width;

        // Up
        if (mouseIndex - width >= 0 && map.Tiles[mouseIndex - width] != 1)
            availableIndexes.Add(mouseIndex - width);
        
        // Left
        if (mouseIndex % width != 0 && map.Tiles[mouseIndex - 1] != 1)
            availableIndexes.Add(mouseIndex - 1);
        
        // Down
        if (mouseIndex + width <= map.Tiles.Count - 1 && map.Tiles[mouseIndex + width] != 1)
            availableIndexes.Add(mouseIndex + width);
        
        // Right
        if ((mouseIndex + 1) % width != 0 && map.Tiles[mouseIndex + 1] != 1)
            availableIndexes.Add(mouseIndex + 1);

        int randomIndex = Random.Shared.Next(availableIndexes.Count);

        int chosenIndex = availableIndexes[randomIndex];

        mouse.NextPosition = new Position { X = chosenIndex / width, Y = chosenIndex % width };
    }

    static private void FindNextPositionRightWall(Mouse mouse, Map map)
    {
        int width = map.GridConfig.Width;
        int mouseIndex = mouse.Position.X + mouse.Position.Y * width;

        Orientation[] priorities =
        {
            (Orientation)(((int)mouse.Orientation + 1) % 4),
            mouse.Orientation,
            (Orientation)(((int)mouse.Orientation + 3) % 4),
            (Orientation)(((int)mouse.Orientation + 2) % 4)
        };

        int nextIndex = -1;
        foreach (Orientation orientation in priorities)
        {
            switch (orientation)
            {
                case Orientation.Right:
                    if ((mouseIndex + 1) % width != 0 && map.Tiles[mouseIndex + 1] != 1)
                        nextIndex = mouseIndex + 1;
                    break;

                case Orientation.Left:
                    if (mouseIndex % width != 0 && map.Tiles[mouseIndex - 1] != 1)
                        nextIndex = mouseIndex - 1;
                    break;
                    
                case Orientation.Up:
                    if (mouseIndex - width >= 0 && map.Tiles[mouseIndex - width] != 1)
                        nextIndex = mouseIndex - width;
                    break;

                case Orientation.Down:
                    if (mouseIndex + width <= map.Tiles.Count - 1 && map.Tiles[mouseIndex + width] != 1)
                        nextIndex = mouseIndex + width;
                    break;
            }

            if (nextIndex != -1)
                break;
        }

        mouse.NextPosition = new Position { X = nextIndex / width, Y = nextIndex % width };
    }

    static private void HandleCollisions(List<Mouse> mice)
    {
        var collisions = mice.GroupBy(m => new {m.NextPosition.X, m.NextPosition.Y}).Where(g => g.Count() > 1);

        foreach(var collision in collisions)
        {
            Mouse[] fighters = collision.ToArray();

            int fightWinnerIndex = Random.Shared.Next(fighters.Length);

            for (int i = 0; i < fighters.Length; ++i)
            {
                if (i !=  fightWinnerIndex) // Loser
                {
                    mice[i].NextPosition = mice[i].Position;
                    
                    if (mice[i].ContextualState != null)
                    {
                        mice[i].ContextualState.Fight = false;
                    }
                }
                else // Winner
                {
                    if (mice[i].ContextualState != null)
                    {
                        mice[i].ContextualState.Fight = true;
                    }
                }
            }
        }
    }

    static private void HandleCheese(List<Mouse> mice, List<MapObject> objects)
    {
        foreach(Mouse mouse in mice)
        {
            foreach(MapObject obj in objects)
            {
                if (obj.Type == ObjectType.Cheese
                    && !obj.State.Eaten
                    && mouse.NextPosition.X == obj.Position.X
                    && mouse.NextPosition.Y == obj.Position.Y)
                {
                    obj.State.Eaten = true;
                    mouse.CheeseEatenId = obj.Id;
                }
            }
        }
    }

    static private void MakeDecisions(List<Mouse> mice)
    {
        List<Decision> decisions = new List<Decision>();

        foreach (Mouse mouse in mice)
        {
            List<Action> actions = new List<Action>();

            Position nextPosition = new Position
            {
                X = mouse.NextPosition.X,
                Y = mouse.NextPosition.Y
            };
            
            actions.Add(new MoveAction
            {
                ActionType = ActionType.Move,
                Position = nextPosition
            });

            if (mouse.CheeseEatenId != null)
            {
                actions.Add(new InteractAction
                {
                    ActionType = ActionType.EatCheese,
                    ObjectId = (int)mouse.CheeseEatenId
                });
            }
            
            Decision decision = new Decision
            {
                MouseId = mouse.Id,
                Actions = actions
            };
            
            decisions.Add(decision);
        }

        ToServer toServer = new ToServer { Decisions = decisions };

        var options = new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

        string jsonString = JsonSerializer.Serialize(toServer, options);

        Console.WriteLine(jsonString); // remplacer par envoi au serveur
    }
}