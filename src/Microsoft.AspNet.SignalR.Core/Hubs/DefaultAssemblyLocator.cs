// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the Apache License, Version 2.0. See License.txt in the project root for license information.

using System;
using System.Collections.Generic;
using System.Reflection;
#if NETCOREAPP
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Microsoft.Extensions.DependencyModel;
#endif

namespace Microsoft.AspNet.SignalR.Hubs
{
    public class DefaultAssemblyLocator : IAssemblyLocator
    {
        public virtual IList<Assembly> GetAssemblies()
        {
#if NETCOREAPP
            // .NET Core loads assemblies lazily, so assemblies containing hubs might not be loaded yet.
            return AppDomain.CurrentDomain.GetAssemblies()
                            .Concat(DependencyContextAssemblies.Value)
                            .Distinct()
                            .ToList();
#else
            return AppDomain.CurrentDomain.GetAssemblies();
#endif
        }

#if NETCOREAPP
        private static readonly Lazy<IReadOnlyList<Assembly>> DependencyContextAssemblies =
            new Lazy<IReadOnlyList<Assembly>>(LoadDependencyContextAssemblies);

        // Mirrors how ASP.NET Core MVC discovers application parts: every library in the application's dependency
        // graph that (transitively) depends on SignalR is a candidate for containing hubs.
        [SuppressMessage("Microsoft.Design", "CA1031:DoNotCatchGeneralExceptionTypes", Justification = "Assembly discovery is best effort, unloadable assemblies are skipped.")]
        private static IReadOnlyList<Assembly> LoadDependencyContextAssemblies()
        {
            var context = DependencyContext.Default;
            if (context == null)
            {
                return Array.Empty<Assembly>();
            }

            var signalRLibraries = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { typeof(DefaultAssemblyLocator).Assembly.GetName().Name };
            var libraries = context.RuntimeLibraries.ToDictionary(library => library.Name, StringComparer.OrdinalIgnoreCase);
            var dependsOnSignalR = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

            bool DependsOnSignalR(RuntimeLibrary library)
            {
                if (dependsOnSignalR.TryGetValue(library.Name, out var cached))
                {
                    return cached;
                }

                // Guard against cycles while the answer is being computed
                dependsOnSignalR[library.Name] = false;

                var result = library.Dependencies.Any(dependency =>
                    signalRLibraries.Contains(dependency.Name) ||
                    (libraries.TryGetValue(dependency.Name, out var dependencyLibrary) && DependsOnSignalR(dependencyLibrary)));

                dependsOnSignalR[library.Name] = result;
                return result;
            }

            return context.RuntimeLibraries
                          .Where(DependsOnSignalR)
                          .SelectMany(library => library.GetDefaultAssemblyNames(context))
                          .Select(TryLoad)
                          .Where(assembly => assembly != null)
                          .ToList();
        }

        [SuppressMessage("Microsoft.Design", "CA1031:DoNotCatchGeneralExceptionTypes", Justification = "Assembly discovery is best effort, unloadable assemblies are skipped.")]
        private static Assembly TryLoad(AssemblyName assemblyName)
        {
            try
            {
                return Assembly.Load(assemblyName);
            }
            catch
            {
                return null;
            }
        }
#endif
    }
}
