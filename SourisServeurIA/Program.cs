using SourisServeurIA;
using SourisServeurIA.WebServices;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;

// Serveur -> IA JSON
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
        var options = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        };
        // remplacer par appeler fonction avec path en argument
        //string mapFilePath = "../../../maze123.json";
        //string mapJsonString = File.ReadAllText(mapFilePath);
        //Map map = JsonSerializer.Deserialize<Map>(mapJsonString, options);

        //TODO: load the map first. The test ServeurToIA.json doesn't fit the server data for testing.
        string mapJsonString = HttpMiniClient.GetRawStringAsync("http://127.0.0.1:5000/").GetAwaiter().GetResult();
        List<Map> maps = JsonSerializer.Deserialize<List<Map>>(mapJsonString, options);
        Map map = maps[0];

        var server = new TcpMiniServer(IPAddress.Loopback, 5013);
        server.FromServerReceived += (_, e) =>
        {
            Console.WriteLine("running ai from event");
            RunAiBatchAndSend(e.Items, map, server);
            Console.WriteLine("done running ai, and sent to server");
        };

        server.Start();
        Console.WriteLine("Server running on 127.0.0.1:5013. Press Enter to stop...");
        Console.ReadLine();

        server.DisposeAsync().AsTask().GetAwaiter().GetResult();

    }

    static private void FindNextPositionRandom(Mouse mouse, Map map)
    {
        Orientation[] directions =
        {
            Orientation.Up,
            Orientation.Left,
            Orientation.Down,
            Orientation.Right
        };

        List<Position> availablePositions = new();
        foreach (Orientation dir in directions)
        {
            Position candidate = GetNeighbor(mouse.Position, dir);
            if (IsWalkable(map, candidate.X, candidate.Y))
            {
                availablePositions.Add(candidate);
            }
        }

        if (availablePositions.Count == 0)
        {
            mouse.NextPosition = new Position { X = mouse.Position.X, Y = mouse.Position.Y };
            return;
        }

        int randomIndex = Random.Shared.Next(availablePositions.Count);
        mouse.NextPosition = availablePositions[randomIndex];
    }

    static private void FindNextPositionRightWall(Mouse mouse, Map map)
    {
        Orientation[] priorities =
        {
            (Orientation)(((int)mouse.Orientation + 1) % 4),
            mouse.Orientation,
            (Orientation)(((int)mouse.Orientation + 3) % 4),
            (Orientation)(((int)mouse.Orientation + 2) % 4)
        };

        foreach (Orientation orientation in priorities)
        {
            Position candidate = GetNeighbor(mouse.Position, orientation);
            if (IsWalkable(map, candidate.X, candidate.Y))
            {
                mouse.NextPosition = candidate;
                return;
            }
        }

        mouse.NextPosition = new Position { X = mouse.Position.X, Y = mouse.Position.Y };
    }

    static private void HandleCollisions(List<Mouse> mice)
    {
        var collisions = mice
            .GroupBy(m => new { m.NextPosition.X, m.NextPosition.Y })
            .Where(g => g.Count() > 1);

        foreach (var collision in collisions)
        {
            Mouse[] fighters = collision.ToArray();

            int fightWinnerIndex = Random.Shared.Next(fighters.Length);

            for (int i = 0; i < fighters.Length; ++i)
            {
                if (i != fightWinnerIndex) // Loser
                {
                    fighters[i].NextPosition = new Position
                    {
                        X = fighters[i].Position.X,
                        Y = fighters[i].Position.Y
                    };

                    if (fighters[i].ContextualState != null)
                    {
                        fighters[i].ContextualState.Fight = false;
                    }
                }
                else // Winner
                {
                    if (fighters[i].ContextualState != null)
                    {
                        fighters[i].ContextualState.Fight = true;
                    }
                }
            }
        }
    }

    static private void HandleCheese(List<Mouse> mice, List<MapObject> objects)
    {
        foreach (Mouse mouse in mice)
        {
            mouse.CheeseEatenId = null;

            foreach (MapObject obj in objects)
            {
                if (obj.Type == ObjectType.Cheese
                    && mouse.NextPosition.X == obj.Position.X
                    && mouse.NextPosition.Y == obj.Position.Y)
                {
                    mouse.CheeseEatenId = obj.Id;
                    break;
                }
            }
        }
    }

    // @deprecated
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

    static void RunAiAndSend(FromServer fromServer, Map map, TcpMiniServer server)
    {
        if (fromServer.Mice is null)
        {
            return;
        }

        // TODO: uncomment when using real map, and positions...
        /*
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
        HandleCheese(fromServer.Mice, fromServer.Objects ?? new List<MapObject>());
        ToServer toServer = BuildDecisions();
        */

        ToServer toServer = BuildTestDecisions();
        SendToServer(server, toServer);
    }

    static void RunAiBatchAndSend(IReadOnlyList<FromServer> items, Map map, TcpMiniServer server)
    {
        List<List<Decision>> batchDecisions = new();

        foreach (FromServer fromServer in items)
        {
            if (fromServer.Mice is null)
            {
                batchDecisions.Add(new List<Decision>());
                continue;
            }

            foreach (Mouse mouse in fromServer.Mice)
            {
                if (!mouse.State.Alive)
                {
                    mouse.NextPosition = new Position { X = mouse.Position.X, Y = mouse.Position.Y };
                    continue;
                }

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
            HandleCheese(fromServer.Mice, fromServer.Objects ?? new List<MapObject>());

            ToServer sessionDecisions = BuildDecisions(fromServer.Mice);
            batchDecisions.Add(sessionDecisions.Decisions ?? new List<Decision>());
        }

        server.SendDecisionsBatchAsync(batchDecisions).GetAwaiter().GetResult();
    }

    static ToServer BuildDecisions(List<Mouse> mice)
    {
        List<Decision> decisions = new();

        foreach (Mouse mouse in mice)
        {
            List<Action> actions = new()
        {
            new MoveAction
            {
                ActionType = ActionType.Move,
                Position = new Position
                {
                    X = mouse.NextPosition.X,
                    Y = mouse.NextPosition.Y
                }
            }
        };

            if (mouse.CheeseEatenId != null)
            {
                actions.Add(new InteractAction
                {
                    ActionType = ActionType.EatCheese,
                    ObjectId = (int)mouse.CheeseEatenId
                });
            }

            decisions.Add(new Decision
            {
                MouseId = mouse.Id,
                Actions = actions
            });
        }

        return new ToServer { Decisions = decisions };
    }
    static ToServer BuildTestDecisions()
    {
        List<Decision> decisions = new()
    {
        new Decision
        {
            MouseId = 1,
            Actions = new List<Action>
            {
                new MoveAction
                {
                    ActionType = ActionType.Move,
                    Position = new Position { X = 2, Y = 3 }
                }
            }
        },
        new Decision
        {
            MouseId = 2,
            Actions = new List<Action>
            {
                new MoveAction
                {
                    ActionType = ActionType.Move,
                    Position = new Position { X = 5, Y = 1 }
                },
                new InteractAction
                {
                    ActionType = ActionType.EatCheese,
                    ObjectId = 10
                }
            }
        },
        new Decision
        {
            MouseId = 3,
            Actions = new List<Action>
            {
                new MoveAction
                {
                    ActionType = ActionType.Move,
                    Position = new Position { X = 4, Y = 4 }
                }
            }
        }
    };

        return new ToServer { Decisions = decisions };
    }

    static private bool IsWalkable(Map map, int row, int col)
    {
        int width = map.GridConfig.Width;
        int height = map.GridConfig.Height;
        if (row < 0 || col < 0 || row >= height || col >= width) return false;

        int index = row * width + col;
        return index >= 0 && index < map.Tiles.Count && map.Tiles[index] != 1;
    }

    static private Position GetNeighbor(Position pos, Orientation orientation) => orientation switch
    {
        Orientation.Up => new Position { X = pos.X - 1, Y = pos.Y },
        Orientation.Down => new Position { X = pos.X + 1, Y = pos.Y },
        Orientation.Left => new Position { X = pos.X, Y = pos.Y - 1 },
        Orientation.Right => new Position { X = pos.X, Y = pos.Y + 1 },
        _ => new Position { X = pos.X, Y = pos.Y }
    };

    static void SendToServer(TcpMiniServer server, ToServer toServer)
    {
        server.SendToServerAsync(toServer).GetAwaiter().GetResult();
    }
}