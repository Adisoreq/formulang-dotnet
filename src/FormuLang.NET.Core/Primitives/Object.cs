using FormuLang.NET.Abstractions.Primitives;
using FormuLang.NET.Core.Utils;

namespace FormuLang.NET.Core.Primitives
{
    public class Object : IObject
    {
        protected readonly Dictionary<string, Container> _properties;

        // Keys in the order in which they were defined (docs/standards/core/functions/KEYS.md)
        private readonly List<string> _order;

        public Object() : this(0) { }

        /// <summary>
        /// An empty object with room for <paramref name="capacity"/> properties, e.g. for the attributes of a candle.
        /// </summary>
        public Object(int capacity)
        {
            _properties = new Dictionary<string, Container>(capacity);
            _order = new List<string>(capacity);
        }

        // Number of the variables among the containers, and a counter of the changes of the keys or the containers
        private int _variableCount;
        private int _revision;

        /// <summary>
        /// A counter that changes whenever a key is added or removed or a container is replaced (not when the value of a
        /// variable changes), so a context can tell that the keys of its environment did not change.
        /// </summary>
        internal int Revision => _revision;

        /// <summary>
        /// Number of the variables among the properties.
        /// </summary>
        internal int VariableCount => _variableCount;

        public IEnumerable<string> Keys => _order;

        public IContainer GetProperty(string key) => _properties[key];

        public bool HasKey(string key) => _properties.ContainsKey(key);

        /// <summary>
        /// The container of a key, found with one lookup.
        /// </summary>
        internal bool TryGetContainer(string key, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Container? container)
            => _properties.TryGetValue(key, out container);

        public bool IsEmpty() => _properties.Count == 0;

        public bool InitConstant(string key, IValue value)
        {
            if (_properties.ContainsKey(key))
                return false;

            _properties[key] = new Constant(key, value);
            _order.Add(key);
            _revision++;
            return true;
        }

        public bool InitVariable(string key, IValue value)
        {
            if (_properties.ContainsKey(key))
                return false;

            _properties[key] = new Variable(key, value);
            _order.Add(key);
            _revision++;
            _variableCount++;
            return true;
        }

        public IError SetProperty(string key, IValue value)
        {
            if (!_properties.TryGetValue(key, out Container? container))
                return Errors.InvalidKeyError($"Key '{key}' does not exist.");

            return container.SetValue(value);
        }

        /// <summary>
        /// Creates a constant, or replaces an existing property with a constant. Meant for the host application, e.g. to
        /// set the current iteration of a loop context; a formula can never change a constant.
        /// </summary>
        public void SetConstant(string key, IValue value) => SetContainer(new Constant(key, value));

        /// <summary>
        /// Creates or replaces a property with the given container, e.g. a <see cref="ComputedConstant"/>. An existing key
        /// keeps its position in <see cref="Keys"/>.
        /// </summary>
        public void SetContainer(Container container)
        {
            if (_properties.TryGetValue(container.Name, out Container? replaced))
                Forget(replaced);
            else
                _order.Add(container.Name);

            _properties[container.Name] = container;
            _revision++;

            if (container.ContainerType == ContainerType.Variable)
                _variableCount++;
        }

        /// <summary>
        /// Removes a property (variable or constant).
        /// </summary>
        /// <returns>False if the key does not exist.</returns>
        public bool RemoveProperty(string key)
        {
            if (!_properties.Remove(key, out Container? removed))
                return false;

            _order.Remove(key);
            Forget(removed);
            return true;
        }

        private void Forget(Container container)
        {
            _revision++;

            if (container.ContainerType == ContainerType.Variable)
                _variableCount--;
        }

        public override string ToString() => StringConverter.ObjectToString(this);
    }
}
