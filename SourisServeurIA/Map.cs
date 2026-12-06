using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace SourisServeurIA
{
    public class GridConfig
    {
        public int Width { get; set; }
        public int Height { get; set; }
    }

    public class Map
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public GridConfig GridConfig { get; set; }
        public List<int> Tiles { get; set; }
    }
}
