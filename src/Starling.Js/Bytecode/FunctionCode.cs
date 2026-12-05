// SPDX-License-Identifier: Apache-2.0
namespace Starling.Js.Bytecode;

/// <summary>
/// The code of one function: either its compiled <see cref="Chunk"/>, or its
/// source and the scope facts needed to compile it at the first call.
/// </summary>
/// <remarks>
/// The facts that a closure needs before its first call are properties of
/// this class, so reading them does not compile the body. One instance may be
/// reached from several threads; the body still compiles once.
/// </remarks>
public sealed class FunctionCode
{
    private abstract class State;

    private sealed class Pending(PendingFunctionBody body) : State
    {
        public PendingFunctionBody Body { get; } = body;
    }

    private sealed class Compiled(Chunk chunk) : State
    {
        public Chunk Chunk { get; } = chunk;
    }

    private volatile State _state;

    /// <summary>See <see cref="Chunk.IsStrict"/>.</summary>
    public bool IsStrict { get; }

    /// <summary>See <see cref="Chunk.IsArrow"/>.</summary>
    public bool IsArrow { get; }

    /// <summary>See <see cref="Chunk.CapturesWith"/>.</summary>
    public bool CapturesWith { get; }

    public FunctionCode(Chunk chunk)
    {
        ArgumentNullException.ThrowIfNull(chunk);
        _state = new Compiled(chunk);
        IsStrict = chunk.IsStrict;
        IsArrow = chunk.IsArrow;
        CapturesWith = chunk.CapturesWith;
    }

    internal FunctionCode(PendingFunctionBody body)
    {
        _state = new Pending(body);
        IsStrict = body.IsStrict;
        IsArrow = body.IsArrow;
        CapturesWith = body.CapturesWith;
    }

    /// <summary>The compiled body. The first read of a function that has not
    /// run compiles it, and throws <see cref="Parse.JsParseException"/> when
    /// too little native stack is left to walk the body. A later read tries
    /// again.</summary>
    public Chunk Chunk => _state is Compiled compiled ? compiled.Chunk : CompileOnce();

    private Chunk CompileOnce()
    {
        if (_state is not Pending pending)
        {
            return ((Compiled)_state).Chunk;
        }

        lock (pending)
        {
            if (_state is Compiled done)
            {
                return done.Chunk;
            }

            var chunk = pending.Body.Compile();
            _state = new Compiled(chunk);
            return chunk;
        }
    }
}

/// <summary>A function body that has not been compiled, with the facts about
/// it that are known without compiling.</summary>
internal abstract class PendingFunctionBody
{
    public abstract bool IsStrict { get; }

    public abstract bool IsArrow { get; }

    public abstract bool CapturesWith { get; }

    /// <summary>Compiles the body. Each call gives equivalent code.</summary>
    public abstract Chunk Compile();
}
