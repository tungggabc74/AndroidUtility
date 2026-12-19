using System;
using Microsoft.UI.Dispatching;

namespace AndroidUtility.App.Infrastructure
{
    public sealed class UiDispatcher
    {
        private DispatcherQueue _queue;
        private volatile bool _isDetached;

        public void Attach(DispatcherQueue queue)
        {
            _isDetached = false;
            _queue = queue;
        }

        public void Detach()
        {
            _isDetached = true;
            _queue = null;
        }

        public void Run(Action action)
        {
            if (action == null || _isDetached) return;
            var q = _queue;
            if (q == null || q.HasThreadAccess)
            {
                if (!_isDetached) action();
                return;
            }

            q.TryEnqueue(() =>
            {
                if (!_isDetached) action();
            });
        }
    }
}
