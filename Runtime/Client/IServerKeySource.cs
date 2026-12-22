using System;

namespace Cuvara.Netcode.Client
{
    /// <summary>Resolves a server key by name; implementations must never log the resolved value.</summary>
    public interface IServerKeySource
    {
        /// <summary>Resolves a name to a runtime value without storing it in a profile.</summary>
        bool TryResolve(string name, out string value);
    }

    /// <summary>Reads a named server key from an environment variable.</summary>
    public sealed class EnvironmentServerKeySource : IServerKeySource
    {
        /// <summary>Reads the environment variable named by <paramref name="name"/>.</summary>
        public bool TryResolve(string name, out string value)
        {
            value = Environment.GetEnvironmentVariable(name);
            return !string.IsNullOrEmpty(value);
        }
    }

    /// <summary>Reads named values from process command-line arguments.</summary>
    public sealed class CommandLineServerKeySource : IServerKeySource
    {
        private readonly string[] args;
        /// <summary>Creates a source from arguments, defaulting to the process arguments.</summary>
        public CommandLineServerKeySource(string[] args = null)
        {
            this.args = args ?? Environment.GetCommandLineArgs();
        }
        /// <summary>Resolves <c>--name=value</c>, <c>-name=value</c>, or <c>-name value</c>.</summary>
        public bool TryResolve(string name, out string value)
        {
            value = null;
            for (var i = 0; i < args.Length; i++)
            {
                var arg = args[i] ?? string.Empty;
                if (arg.StartsWith("--" + name + "=", StringComparison.Ordinal)
                    || arg.StartsWith("-" + name + "=", StringComparison.Ordinal))
                {
                    value = arg.Substring(arg.IndexOf('=') + 1);
                    return !string.IsNullOrEmpty(value);
                }
                if (arg == "--" + name || arg == "-" + name)
                {
                    if (i + 1 < args.Length)
                    {
                        value = args[i + 1];
                    }
                    return !string.IsNullOrEmpty(value);
                }
            }
            return false;
        }
    }

    /// <summary>Tries sources in order and returns the first non-empty value.</summary>
    public sealed class CompositeServerKeySource : IServerKeySource
    {
        private readonly IServerKeySource[] sources;
        /// <summary>Creates a composite source from the supplied sources.</summary>
        public CompositeServerKeySource(params IServerKeySource[] sources)
        {
            this.sources = sources ?? Array.Empty<IServerKeySource>();
        }
        /// <summary>Resolves a name using the first source that returns a non-empty value.</summary>
        public bool TryResolve(string name, out string value)
        {
            foreach (var source in sources)
            {
                if (source != null && source.TryResolve(name, out value) && !string.IsNullOrEmpty(value))
                {
                    return true;
                }
            }
            value = null;
            return false;
        }
    }

#if UNITY_5_3_OR_NEWER
    /// <summary>Opt-in Resources lookup; the referenced text ships in the build.</summary>
    public sealed class ResourcesServerKeySource : IServerKeySource
    {
        private readonly string folder;
        /// <summary>Creates a Resources source rooted at an optional folder.</summary>
        public ResourcesServerKeySource(string folder = "")
        {
            this.folder = folder ?? string.Empty;
        }
        /// <summary>Loads and trims a named TextAsset; never log the resolved value.</summary>
        public bool TryResolve(string name, out string value)
        {
            var asset = UnityEngine.Resources.Load<UnityEngine.TextAsset>(string.IsNullOrEmpty(folder) ? name : folder + "/" + name);
            value = asset == null ? null : asset.text.Trim();
            return !string.IsNullOrEmpty(value);
        }
    }
#endif
}
