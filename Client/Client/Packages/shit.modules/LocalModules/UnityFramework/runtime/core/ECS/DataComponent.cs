using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Core
{
    public class DataComponent<T> : SComponent
    {
        public T Value { get; set; }
    }
}
