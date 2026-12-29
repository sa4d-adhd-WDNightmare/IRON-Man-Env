using System.Runtime.CompilerServices;

// The workspace tests substitute fake process/window platforms through the internal seams.
[assembly: InternalsVisibleTo("IronManEnv.Tests")]
