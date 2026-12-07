using System.Runtime.CompilerServices;
using FormuLang.NET.Abstractions.Functions;
using FormuLang.NET.Abstractions.Primitives;
using FormuLang.NET.Abstractions.Processing;
using FormuLang.NET.Abstractions.Structures;
using FormuLang.NET.Core.Functions;
using FormuLang.NET.Core.Primitives;
using FormuLang.NET.Core.Structures;

namespace FormuLang.NET.Core.Processing
{
    /// <summary>
    /// Evaluation stage (docs/semantics/evaluation.md): resolves every sequence by traversing its parsing queue bottom-up,
    /// and stops the execution when the root of a sequence returns an Error other than <c>SUCCESS</c>.
    /// </summary>
    /// <remarks>
    /// Every sequence is compiled once for every environment into delegates, so a formula executed for every candle or
    /// element does not interpret the tree again (see <see cref="Compile"/>). The order of evaluation and the results are
    /// those of the parsing queue.
    /// </remarks>
    public class Evaluator : IEvaluator
    {
        public EvaluationResult Evaluate(ParsingResult formula, IContext context)
        {
            IValue? last = null;
            IEnvironment environment = context.Environment;

            foreach (Sequence sequence in formula.Sequences)
            {
                IValue result = Compiled(sequence, environment, formulaSequence: true)(context, null);

                if (result.Type.Base == Types.ErrorName && result.Raw is IError error && error.IsFailed())
                {
                    if (!SuppressErrors(context))
                        return new EvaluationResult(result, error);

                    result = Value.Null();
                }

                last = result;
            }

            return new EvaluationResult(last ?? Value.Success(), Errors.Success());
        }

        IEvaluationResult IEvaluator.Evaluate(IParsingResult formula, IContext context)
        {
            if (formula is not ParsingResult parsed)
                throw new ArgumentException($"{nameof(Evaluator)} evaluates only the result of {nameof(Parser)}.", nameof(formula));

            return Evaluate(parsed, context);
        }

        private static bool SuppressErrors(IContext context)
            => context.EnvironmentVariables.HasKey("suppress_errors")
               && context.EnvironmentVariables.GetProperty("suppress_errors").GetValue().Raw is true;

        /// <summary>
        /// Lambda parameters bound by one invocation, chained to the scope the lambda was created in. A name given twice in
        /// one parameter list is the last one.
        /// </summary>
        internal sealed class Scope(IReadOnlyList<string> names, IValue[] values, Scope? parent)
        {
            public IValue? Lookup(string name)
            {
                for (int i = names.Count - 1; i >= 0; i--)
                {
                    if (names[i] == name)
                        return values[i];
                }

                return parent?.Lookup(name);
            }
        }

        /// <summary>
        /// A compiled sequence or node: its value in a context, with the parameters of the enclosing lambdas.
        /// </summary>
        internal delegate IValue Run(IContext context, Scope? scope);

        private delegate IValue Invoker(IValue[] arguments, IContext context);

        // Compilation
        //
        // A sequence is compiled in one of two ways, chosen by the same analysis as the order of evaluation:
        //
        // - A tree: when the sequence has only side-effect-free functions (apart from an assignment at its root) and no
        //   writes to the memory (or one write and no IF, AND or OR), every node is a delegate that computes its children
        //   and then itself. The order of the nodes cannot change a result then, and the branch of an IF with a Boolean
        //   condition that is not selected is skipped (docs/standards/core/functions/IF.md, "Performance").
        // - A queue: any other sequence follows the parsing queue (or, when it may skip branches, the selected path) with
        //   the values kept per node, and the writes to the memory are tracked per call, so the writes of the nodes that
        //   are not on the selected path are discarded.
        //
        // The functions defined when a sequence is compiled are resolved once (a function cannot be redefined; an
        // extension standard that adds overloads changes the revision of the functions of the environment, so the
        // sequence is compiled again); a function that is not defined yet is looked up in every call.

        private sealed record CompiledSequence(IEnvironment Environment, int Revision, bool FormulaSequence, Run Run);

        private static readonly ConditionalWeakTable<Sequence, CompiledSequence> CompiledSequences = new();

        internal static Run Compiled(Sequence sequence, IEnvironment environment, bool formulaSequence)
        {
            int revision = Executor.FunctionsRevision(environment);

            if (CompiledSequences.TryGetValue(sequence, out CompiledSequence? known)
                && ReferenceEquals(known.Environment, environment) && known.Revision == revision
                && known.FormulaSequence == formulaSequence)
            {
                return known.Run;
            }

            Run run = Compile(sequence, environment, formulaSequence);
            CompiledSequences.AddOrUpdate(sequence, new CompiledSequence(environment, revision, formulaSequence, run));
            return run;
        }

        private static Run Compile(Sequence sequence, IEnvironment environment, bool formulaSequence)
        {
            bool hasIf = false;
            bool pure = IsPureSequence(sequence, environment, ref hasIf);

            if (pure && (!WritesMemory(sequence.Root, environment) || WritesOnceOnEveryPath(sequence.Root, environment)))
                return CompileTree(sequence.Root, environment, formulaSequence);

            return CompileQueue(sequence, environment, formulaSequence, skips: pure && hasIf);
        }

        // Tree

        private static Run CompileTree(ExpressionNode node, IEnvironment environment, bool root) => node switch
        {
            CallNode call => CompileTreeCall(call, environment),
            LambdaNode lambda => CompileLambda(lambda, environment),
            _ => CompileLeaf(node, root),
        };

        private static Run CompileTreeCall(CallNode call, IEnvironment environment)
        {
            IFunction? resolved = environment.GetFunction(call.Name);
            IReadOnlyList<ExpressionNode> children = call.Children;
            IValue? reference = VariableArgument(call, resolved);
            var runs = new Run[children.Count];

            for (int i = 0; i < runs.Length; i++)
                runs[i] = i == 0 && reference != null ? (_, _) => reference : CompileTree(children[i], environment, root: false);

            Invoker invoke = CreateInvoker(call, resolved);

            if (call.Name == IfName && runs.Length == 3)
            {
                Run condition = runs[0], then = runs[1], otherwise = runs[2];

                return (context, scope) =>
                {
                    IValue value = condition(context, scope);

                    // IF(true, then, else) returns then, IF(false, then, else) returns else, unchanged
                    if (value.Type.Base == Types.BooleanName)
                        return (value.Raw is true ? then : otherwise)(context, scope);

                    return invoke([value, then(context, scope), otherwise(context, scope)], context);
                };
            }

            switch (runs.Length)
            {
                case 0:
                    return (context, _) => invoke([], context);

                case 1:
                {
                    Run a = runs[0];
                    return (context, scope) => invoke([a(context, scope)], context);
                }

                case 2:
                {
                    Run a = runs[0], b = runs[1];
                    return (context, scope) => invoke([a(context, scope), b(context, scope)], context);
                }

                case 3:
                {
                    Run a = runs[0], b = runs[1], c = runs[2];
                    return (context, scope) => invoke([a(context, scope), b(context, scope), c(context, scope)], context);
                }

                default:
                    return (context, scope) =>
                    {
                        var arguments = new IValue[runs.Length];

                        for (int i = 0; i < runs.Length; i++)
                            arguments[i] = runs[i](context, scope);

                        return invoke(arguments, context);
                    };
            }
        }

        /// <summary>
        /// The variable argument of SET, INIT and COND_SET: the variable itself, not its value.
        /// </summary>
        private static IValue? VariableArgument(CallNode call, IFunction? function)
            => function is Procedure { TakesVariable: true } && call.Children.Count > 0 && call.Children[0] is VariableNode variable
                ? variable.Variable.ToValue()
                : null;

        /// <summary>
        /// Invokes the function of a call: the function defined when the sequence is compiled, or the function looked up in
        /// every call (it may be registered later).
        /// </summary>
        private static Invoker CreateInvoker(CallNode call, IFunction? resolved)
        {
            if (resolved != null)
                return resolved.Invoke;

            return (arguments, context) =>
            {
                IFunction? function = context.Environment.GetFunction(call.Name);

                if (function == null)
                    return Value.Error(Errors.UnknownSymbolError($"Function \"{call.Name}\" is not defined."), call.Key);

                if (VariableArgument(call, function) is IValue reference)
                    arguments[0] = reference;

                return function.Invoke(arguments, context);
            };
        }

        private static Run CompileLeaf(ExpressionNode node, bool root)
        {
            switch (node)
            {
                case LiteralNode literal:
                {
                    IValue value = literal.Value;
                    return (_, _) => value;
                }

                case VariableNode variable:
                {
                    VariableReference reference = variable.Variable;

                    if (root && reference.Scope == VariableScope.Context)
                        return (context, _) => ReadOrDeclare(reference.Name, context);

                    return (context, _) => ReadVariable(reference, context);
                }

                case ConstantNode constant:
                {
                    string name = constant.Name;
                    return (context, _) => ReadConstant(name, context);
                }

                case ParameterNode parameter:
                {
                    string name = parameter.Name;
                    return (_, scope) => scope?.Lookup(name)
                        ?? Value.Error(Errors.UnknownSymbolError($"Lambda parameter \"{name}\" has no value."), name);
                }

                default:
                    throw new NotSupportedException($"Unsupported expression node {node.GetType().Name}.");
            }
        }

        private static Run CompileLambda(LambdaNode node, IEnvironment environment)
        {
            // The body is compiled when the lambda is first created, so a body that is never reached costs nothing
            Run? body = null;

            return (context, scope) =>
            {
                body ??= Compiled(node.Body, environment, formulaSequence: false);
                return Value.Delegate(new Lambda(node, body, context, scope), node.Key);
            };
        }

        // Queue

        /// <summary>
        /// A node of a queue-compiled sequence; its value is kept in the slot <see cref="Index"/> of the values of the
        /// sequence.
        /// </summary>
        private sealed class QueueNode(ExpressionNode node, int index, QueueNode[] children)
        {
            public ExpressionNode Node { get; } = node;
            public int Index { get; } = index;
            public QueueNode[] Children { get; } = children;

            /// <summary>The value of a leaf or a lambda.</summary>
            public Run? Leaf { get; init; }

            public Invoker? Invoke { get; init; }

            /// <summary>The variable argument of SET, INIT and COND_SET.</summary>
            public IValue? Reference { get; init; }
        }

        /// <summary>
        /// Writes to the memory of the context (core-1.2) made while a sequence is evaluated: the range of the collected
        /// writes made by every call node, so the writes of the nodes that are not on the selected path can be discarded.
        /// </summary>
        private sealed class WriteTracker(ContextMemory memory)
        {
            public ContextMemory Memory { get; } = memory;
            public Dictionary<QueueNode, (int From, int To)>? Writes { get; set; }
        }

        private static Run CompileQueue(Sequence sequence, IEnvironment environment, bool formulaSequence, bool skips)
        {
            var nodes = new Dictionary<ExpressionNode, QueueNode>(ReferenceEqualityComparer.Instance);

            QueueNode Build(ExpressionNode node)
            {
                if (nodes.TryGetValue(node, out QueueNode? known))
                    return known;

                QueueNode[] children = node.Children.Select(Build).ToArray();
                QueueNode compiled;

                if (node is CallNode call)
                {
                    IFunction? function = environment.GetFunction(call.Name);
                    compiled = new QueueNode(node, nodes.Count, children)
                    {
                        Invoke = CreateInvoker(call, function),
                        Reference = VariableArgument(call, function),
                    };
                }
                else if (node is LambdaNode lambda)
                {
                    compiled = new QueueNode(node, nodes.Count, children) { Leaf = CompileLambda(lambda, environment) };
                }
                else
                {
                    compiled = new QueueNode(node, nodes.Count, children) { Leaf = CompileLeaf(node, formulaSequence && node == sequence.Root) };
                }

                nodes[node] = compiled;
                return compiled;
            }

            QueueNode root = Build(sequence.Root);
            QueueNode[] queue = sequence.Queue.Select(Build).ToArray();
            int count = nodes.Count;

            return (context, scope) =>
            {
                var values = new IValue?[count];
                WriteTracker? tracker = context.Memory is ContextMemory memory ? new WriteTracker(memory) : null;
                IValue value;

                if (skips)
                {
                    value = EvaluateSelected(root, values, context, scope, tracker);
                }
                else
                {
                    foreach (QueueNode node in queue)
                        values[node.Index] = EvaluateQueueNode(node, values, context, scope, tracker);

                    value = values[root.Index]!;
                }

                if (tracker?.Writes != null)
                    DiscardUnselectedWrites(root, values, tracker);

                return value;
            };
        }

        private static IValue EvaluateQueueNode(QueueNode node, IValue?[] values, IContext context, Scope? scope, WriteTracker? tracker)
        {
            if (node.Leaf != null)
                return node.Leaf(context, scope);

            QueueNode[] children = node.Children;
            var arguments = new IValue[children.Length];

            for (int i = 0; i < arguments.Length; i++)
                arguments[i] = i == 0 && node.Reference != null ? node.Reference : values[children[i].Index]!;

            if (tracker == null)
                return node.Invoke!(arguments, context);

            int before = tracker.Memory.PendingCount;
            IValue value = node.Invoke!(arguments, context);
            int after = tracker.Memory.PendingCount;

            if (after > before)
                (tracker.Writes ??= new(ReferenceEqualityComparer.Instance))[node] = (before, after);

            return value;
        }

        /// <summary>
        /// Evaluates a node after its children, top-down, and only the selected branch of an <c>IF</c> whose condition is
        /// a Boolean. A condition of another type goes to <c>IF</c> with both branches, as in the queue.
        /// </summary>
        private static IValue EvaluateSelected(QueueNode node, IValue?[] values, IContext context, Scope? scope, WriteTracker? tracker)
        {
            if (values[node.Index] is IValue known)
                return known;

            IValue value;
            QueueNode[] children = node.Children;

            if (node.Node is CallNode { Name: IfName } && children.Length == 3)
            {
                IValue condition = EvaluateSelected(children[0], values, context, scope, tracker);

                if (condition.Type.Base == Types.BooleanName)
                {
                    // IF(true, then, else) returns then, IF(false, then, else) returns else, unchanged
                    value = EvaluateSelected(condition.Raw is true ? children[1] : children[2], values, context, scope, tracker);
                    values[node.Index] = value;
                    return value;
                }
            }

            foreach (QueueNode child in children)
                EvaluateSelected(child, values, context, scope, tracker);

            value = EvaluateQueueNode(node, values, context, scope, tracker);
            values[node.Index] = value;
            return value;
        }

        // Memory writes on the selected path only (docs/core/context.md, "Memory", rule 2)
        //
        // All the arguments of IF, AND and OR are computed before the call, so a STORE or CLEAR in a branch of IF that is
        // not selected, or in an argument of AND / OR after the deciding one, is executed too. Its write is collected with
        // the call node that made it (also through a lambda invoked by the call), and discarded when the sequence is
        // complete.

        private const string AndName = "AND";
        private const string OrName = "OR";

        private static void DiscardUnselectedWrites(QueueNode root, IValue?[] values, WriteTracker tracker)
        {
            var selected = new HashSet<QueueNode>(ReferenceEqualityComparer.Instance);
            MarkSelected(root, values, selected);

            foreach (var (node, (from, to)) in tracker.Writes!)
            {
                if (!selected.Contains(node))
                    tracker.Memory.Discard(from, to);
            }
        }

        /// <summary>
        /// Marks the nodes on the selected path: the condition of <c>IF</c> and its selected branch (none for a condition
        /// that is not a Boolean, because <c>IF</c> then selects no branch), the arguments of <c>AND</c> / <c>OR</c> up to
        /// the deciding one, and every child of the other nodes.
        /// </summary>
        private static void MarkSelected(QueueNode node, IValue?[] values, HashSet<QueueNode> selected)
        {
            selected.Add(node);

            if (node.Node is not CallNode call)
                return;

            QueueNode[] children = node.Children;

            if (call.Name == IfName && children.Length == 3)
            {
                MarkSelected(children[0], values, selected);

                if (values[children[0].Index] is IValue condition && condition.Type.Base == Types.BooleanName && condition.Raw is bool selectThen)
                    MarkSelected(selectThen ? children[1] : children[2], values, selected);

                return;
            }

            if ((call.Name == AndName || call.Name == OrName) && children.Length >= 2)
            {
                bool deciding = call.Name == OrName;

                foreach (QueueNode child in children)
                {
                    MarkSelected(child, values, selected);

                    if (values[child.Index] is IValue value && value.Type.Base == Types.BooleanName && value.Raw is bool b && b == deciding)
                        return;
                }

                return;
            }

            foreach (QueueNode child in children)
                MarkSelected(child, values, selected);
        }

        // Analysis of a sequence
        //
        // IF receives both branches computed (docs/standards/core/functions/IF.md), so a branch that is not selected is
        // computed only for its side effects, and its value (even an Error) is discarded. In a sequence where every
        // function is side-effect free, the branch has no effects either, so it can be skipped, and the order of the
        // nodes cannot change a result.

        private const string IfName = "IF";

        /// <summary>
        /// Whether <paramref name="sequence"/> has only side-effect-free functions, apart from an assignment at its root
        /// (e.g. <c>$x = IF(...)</c>); <paramref name="hasIf"/> tells whether it has an <c>IF</c>.
        /// </summary>
        private static bool IsPureSequence(Sequence sequence, IEnvironment environment, ref bool hasIf)
        {
            if (sequence.Root is CallNode root && environment.GetFunction(root.Name) is Procedure { TakesVariable: true }
                && root.Children.Count > 0 && root.Children[0] is VariableNode)
            {
                for (int i = 1; i < root.Children.Count; i++)
                {
                    if (!IsSideEffectFree(root.Children[i], environment, ref hasIf))
                        return false;
                }

                return true;
            }

            return IsSideEffectFree(sequence.Root, environment, ref hasIf);
        }

        private static bool IsSideEffectFree(ExpressionNode node, IEnvironment environment, ref bool hasIf)
        {
            switch (node)
            {
                case LiteralNode or VariableNode or ConstantNode or ParameterNode:
                    return true;

                case LambdaNode lambda:
                    return IsSideEffectFree(lambda.Body.Root, environment, ref hasIf);

                case CallNode call:
                    // STORE and CLEAR are allowed: their writes in a branch that is not selected are discarded anyway
                    if (environment.GetFunction(call.Name) is not Function function
                        || !(function is Procedure { WritesMemoryOnly: true } || (function.SideEffectFree && function is not Procedure)))
                        return false;

                    if (call.Name == IfName)
                        hasIf = true;

                    for (int i = 0; i < call.Children.Count; i++)
                    {
                        ExpressionNode child = call.Children[i];

                        // A delegate argument is invoked by the function: it must be a lambda (checked as a node) or a
                        // side-effect-free named function, not a delegate from a variable whose body is not known here
                        if (TakesDelegate(function, i) && !IsKnownDelegate(child, environment))
                            return false;

                        if (!IsSideEffectFree(child, environment, ref hasIf))
                            return false;
                    }

                    return true;

                default:
                    return false;
            }
        }

        /// <summary>
        /// Whether a side-effect-free tree (also the bodies of its lambdas) calls a procedure that writes to the memory
        /// (<c>STORE</c>, <c>CLEAR</c>). Only these writes can happen in it, so without them nothing has to be tracked.
        /// </summary>
        private static bool WritesMemory(ExpressionNode node, IEnvironment environment) => node switch
        {
            LambdaNode lambda => WritesMemory(lambda.Body.Root, environment),
            CallNode call => environment.GetFunction(call.Name) is Procedure { WritesMemoryOnly: true }
                || call.Children.Any(child => WritesMemory(child, environment)),
            _ => false,
        };

        /// <summary>
        /// Whether a side-effect-free tree has one call that writes to the memory (also in the body of a lambda) and no
        /// <c>IF</c>, <c>AND</c> or <c>OR</c> outside of the lambdas, e.g. <c>STORE("sum", $sum)</c>. Its writes are then
        /// never discarded, and there are no other writes to order them with (<c>RECALL</c> reads only the memory of the
        /// previous iterations), so it can be evaluated as a tree.
        /// </summary>
        private static bool WritesOnceOnEveryPath(ExpressionNode root, IEnvironment environment)
        {
            int writes = 0;

            bool Count(ExpressionNode node, bool inLambda)
            {
                if (node is LambdaNode lambda)
                    return Count(lambda.Body.Root, true);

                if (node is not CallNode call)
                    return true;

                if (!inLambda && call.Name is IfName or AndName or OrName)
                    return false;

                if (environment.GetFunction(call.Name) is Procedure { WritesMemoryOnly: true })
                    writes++;

                return call.Children.All(child => Count(child, inLambda));
            }

            return Count(root, false) && writes == 1;
        }

        private static bool TakesDelegate(Function function, int position)
            => function.Overloads.Any(o => o.Template.ElementAtOrDefault(position)?.Type.Base == Types.DelegateName
                || (o.Template.LastOrDefault() is { Multiple: true } last && position >= o.Template.Count() - 1
                    && last.Type.Base == Types.DelegateName));

        private static bool IsKnownDelegate(ExpressionNode node, IEnvironment environment) => node switch
        {
            LambdaNode => true,
            ConstantNode constant => environment.GetFunction(constant.Name) is null or Function { SideEffectFree: true },
            LiteralNode => true,
            _ => false,
        };

        // Reading variables (docs/semantics/evaluation.md, "Direct extraction")

        /// <summary>
        /// A container of an object, found with one lookup when the object is a <see cref="Primitives.Object"/>.
        /// </summary>
        private static IContainer? Find(IObject obj, string key)
        {
            if (obj is Primitives.Object core)
                return core.TryGetContainer(key, out Container? container) ? container : null;

            return obj.HasKey(key) ? obj.GetProperty(key) : null;
        }

        /// <summary>
        /// A context variable at the root of a sequence is declared if it does not exist.
        /// </summary>
        private static IValue ReadOrDeclare(string name, IContext context)
        {
            if (Find(context, name) is IContainer container)
                return container.GetValue();

            if (context.Environment.HasKey(name) || context.EnvironmentVariables.HasKey(name))
                return Value.Error(Errors.InvalidIdentifierError($"\"{name}\" symbol is already defined by environment."), "$" + name);

            context.InitVariable(name, Value.Undefined("$" + name));
            return Value.Error(Errors.Success(), "$" + name);
        }

        private static IValue ReadVariable(VariableReference variable, IContext context)
        {
            if (variable.Scope == VariableScope.Environment)
            {
                return Find(context.EnvironmentVariables, variable.Name) is IContainer copy
                    ? copy.GetValue()
                    : Value.Error(Errors.EnvironmentError($"Environment variable \"{variable.Name}\" is not defined."), variable.ToString());
            }

            return Find(context, variable.Name) is IContainer container
                ? container.GetValue()
                : Value.Error(Errors.UnknownSymbolError($"Variable \"{variable.Name}\" is not defined."), variable.ToString());
        }

        /// <summary>
        /// An identifier without a sigil: a context or environment constant, or a named function as a Delegate.
        /// </summary>
        private static IValue ReadConstant(string name, IContext context)
        {
            if (Find(context, name) is { ContainerType: ContainerType.Constant } constant)
                return constant.GetValue();

            if (Find(context.Environment, name) is { ContainerType: ContainerType.Constant } environmentConstant)
                return environmentConstant.GetValue();

            if (context.Environment.GetFunction(name) is IFunction function)
                return Value.Delegate(function, name);

            return Value.Error(Errors.UnknownSymbolError($"Constant \"{name}\" is not defined."), name);
        }
    }

    /// <summary>
    /// Anonymous function created by a lambda expression. Invoking it evaluates the compiled body with the arguments bound
    /// to the parameters; the body is never parsed again.
    /// </summary>
    public sealed class Lambda : Primitive, ILambda
    {
        private readonly LambdaNode _node;
        private readonly Evaluator.Run _body;
        private readonly IContext _context;
        private readonly Evaluator.Scope? _scope;

        public string Name => _node.Key;
        public FunctionType FunctionType => FunctionType.Lambda;
        public IEnumerable<IFunctionOverload> Overloads => [];
        public IReadOnlyList<string> Parameters => _node.Parameters;

        internal Lambda(LambdaNode node, Evaluator.Run body, IContext context, Evaluator.Scope? scope)
            : base(PrimitiveType.Function, Types.Delegate, node.Key)
        {
            _node = node;
            _body = body;
            _context = context;
            _scope = scope;
        }

        public override bool CanAccessValue => true;
        public override IError CanUpdateValue => Errors.OperationError("A lambda function cannot be changed.");
        public override IValue GetValue() => Value.Delegate(this, Name);
        public override IError SetValue(IValue value) => CanUpdateValue;

        /// <summary>
        /// docs/semantics/evaluation.md, "Lambda invocation": no argument matching, only the count is checked.
        /// </summary>
        public IValue Invoke(IEnumerable<IValue> parameters, IContext context)
        {
            // A copy: a lambda created in the body keeps the scope, and the caller may reuse its array of arguments
            IValue[] args = parameters.ToArray();

            if (args.Length != Parameters.Count)
                return Value.Error(Errors.ArgumentError(
                    $"The lambda expects {Parameters.Count} argument(s), but {args.Length} were given."), Name);

            // docs/semantics/evaluation.md, "Invocation depth": a deeper invocation is an OPERATION_ERROR, never a stack overflow
            if (_depth >= MaxDepth)
                return Value.Error(Errors.OperationError(
                    $"Lambda invocations are nested more than {MaxDepth} deep (a recursion that does not stop?)."), Name);

            // A thread with a small stack (e.g. a host thread) could overflow before the limit: an Error is still better
            // than a StackOverflowException, which stops the whole process
            if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
                return Value.Error(Errors.OperationError("Lambda invocations are nested too deep for the stack of this thread."), Name);

            _depth++;
            try
            {
                return _body(_context, new Evaluator.Scope(Parameters, args, _scope));
            }
            finally
            {
                _depth--;
            }
        }

        /// <summary>
        /// Maximum number of lambda invocations running one inside another (docs/semantics/evaluation.md).
        /// </summary>
        public const int MaxDepth = 256;

        // Per thread: the executions of different threads do not share the depth
        [ThreadStatic] private static int _depth;

        public override string ToString() => $"({string.Join(", ", Parameters)}) => any";
    }

    public sealed class EvaluationResult(IValue value, IError error) : IEvaluationResult
    {
        public IValue Value { get; } = value;
        public IError Error { get; } = error;
    }
}
