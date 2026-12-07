using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace SourisServeurIA.WebServices
{
    public class FromServer
    {
        public int MapId { get; set; }
        public List<Mouse> Mice { get; set; }
        public List<MapObject> Objects { get; set; }
    }
}
