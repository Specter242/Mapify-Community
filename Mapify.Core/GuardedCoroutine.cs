using System;
using System.Collections;
using System.Collections.Generic;

namespace Mapify.Core
{
    /// <summary>Owns an iterator's cleanup on completion, failure, or cancellation.</summary>
    public sealed class GuardedCoroutine : IEnumerator, IDisposable
    {
        private readonly Stack<IEnumerator> iterators = new Stack<IEnumerator>();
        private readonly Action<bool> finallyAction;
        private readonly Action<Exception> failureAction;
        private readonly Func<bool> shouldContinue;
        private bool disposed;

        public GuardedCoroutine(IEnumerator inner, Action<bool> finallyAction, Action<Exception> failureAction, Func<bool> shouldContinue = null)
        {
            iterators.Push(inner ?? throw new ArgumentNullException(nameof(inner)));
            this.finallyAction = finallyAction ?? throw new ArgumentNullException(nameof(finallyAction));
            this.failureAction = failureAction ?? throw new ArgumentNullException(nameof(failureAction));
            this.shouldContinue = shouldContinue;
        }

        public object Current { get; private set; }

        public bool MoveNext()
        {
            if (disposed) return false;
            try
            {
                while (iterators.Count > 0)
                {
                    if (shouldContinue != null && !shouldContinue())
                    {
                        Finish(false, null);
                        return false;
                    }
                    IEnumerator top = iterators.Peek();
                    if (!top.MoveNext())
                    {
                        iterators.Pop();
                        (top as IDisposable)?.Dispose();
                        continue;
                    }
                    object current = top.Current;
                    if (current is IEnumerator child)
                    {
                        if (iterators.Contains(child)) throw new InvalidOperationException("A coroutine cannot yield an active ancestor iterator");
                        iterators.Push(child);
                        continue;
                    }
                    Current = current;
                    return true;
                }
            }
            catch (Exception error)
            {
                Finish(false, error);
                return false;
            }
            Finish(true, null);
            return false;
        }

        public void Reset() => throw new NotSupportedException();
        public void Dispose() => Finish(false, null);

        private void Finish(bool completed, Exception error)
        {
            if (disposed) return;
            disposed = true;
            Current = null;
            while (iterators.Count > 0)
            {
                try { (iterators.Pop() as IDisposable)?.Dispose(); }
                catch (Exception disposeError) { error = Combine(error, disposeError); }
            }
            try { finallyAction(completed && error == null); }
            catch (Exception cleanupError) { error = Combine(error, cleanupError); }
            if (error != null) failureAction(error);
        }

        private static Exception Combine(Exception first, Exception second) =>
            first == null ? second : new AggregateException(first, second);
    }
}
