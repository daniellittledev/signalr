// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the Apache License, Version 2.0. See License.txt in the project root for license information.

using System;
using System.Runtime.CompilerServices;
using Microsoft.AspNet.SignalR.Hubs;
using Xunit;

namespace Microsoft.AspNet.SignalR.Tests
{
    public class DefaultDependencyResolverFacts
    {
        [Fact]
        public void DisposablesAreTrackedAndDisposed()
        {
            var resolver = new DefaultDependencyResolver();
            resolver.Register(typeof(MyDisposable), () => new MyDisposable());

            var disposable = resolver.Resolve<MyDisposable>();
            resolver.Dispose();
            Assert.True(disposable.Disposed);
        }

        [Fact]
        public void UntrackedDisposablesAreNotTracked()
        {
            var resolver = new DefaultDependencyResolver();
            resolver.Register(typeof(MyUntrackedDisposable), () => new MyUntrackedDisposable());

            var untrackedDisposableWeakRef = ResolveWeakly<MyUntrackedDisposable>(resolver, dispose: false);

            GC.Collect();
            GC.WaitForPendingFinalizers();
            Assert.False(untrackedDisposableWeakRef.TryGetTarget(out _));
        }

        /// <summary>
        /// Test fix for Bug-3208.  The DefaultDependencyResolver should not retain Hub instances that lead to leaks.
        /// </summary>
        [Fact]
        public void HubReferencesAreNotRetained()
        {
            var resolver = new DefaultDependencyResolver();
            resolver.Register(typeof(DontLeakMeHub), () => new DontLeakMeHub());

            var hubWeakRef = ResolveWeakly<DontLeakMeHub>(resolver, dispose: true);

            GC.Collect();
            GC.WaitForPendingFinalizers();
            Assert.False(hubWeakRef.TryGetTarget(out _));
        }

        // Resolves in a separate, non-inlined frame so no local keeps the instance alive. The .NET Core JIT
        // extends the lifetime of locals to the end of the method in unoptimized builds.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference<T> ResolveWeakly<T>(IDependencyResolver resolver, bool dispose) where T : class, IDisposable
        {
            var instance = resolver.Resolve<T>();
            Assert.NotNull(instance);

            if (dispose)
            {
                instance.Dispose();
            }

            return new WeakReference<T>(instance);
        }

        private class MyDisposable : IDisposable
        {
            public bool Disposed { get; private set; }

            public void Dispose()
            {
                Disposed = true;
            }
        }

        private class MyUntrackedDisposable : MyDisposable, IUntrackedDisposable
        {
        }

        private class DontLeakMeHub : Hub
        {
        }
    }
}
