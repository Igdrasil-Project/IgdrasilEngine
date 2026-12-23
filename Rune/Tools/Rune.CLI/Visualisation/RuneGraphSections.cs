namespace IgdrasilEngine.RuneTooling.Syntax.Graph;

[Flags]
public enum RuneGraphSections
{
    None         = 0,

    Dependencies = 1 << 0,
    Inheritance  = 1 << 1,
    Contracts    = 1 << 2,
    Pipeline     = 1 << 3,
    Stages       = 1 << 4,
    Properties   = 1 << 5,
    Instances    = 1 << 6,
    Resources    = 1 << 7,

    // Presets

    Architecture = Dependencies |
                   Inheritance |
                   Contracts,

    Composition = Dependencies |
                  Inheritance |
                  Stages,

    Execution = Pipeline |
                Stages |
                Resources,

    Data = Properties |
           Instances |
           Resources,

    All = Dependencies |
          Inheritance |
          Contracts |
          Pipeline |
          Stages |
          Properties |
          Instances |
          Resources
}