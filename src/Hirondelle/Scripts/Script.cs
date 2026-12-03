using System.Security.Cryptography;
using System.Text;

namespace Hirondelle.Scripts;

internal record Script
{
    #region Constructors

    public Script(string name, string value) : this(ScriptInfo.Parse(name), value) { }

    public Script(ScriptInfo info, string value)
    {
        ArgumentNullException.ThrowIfNull(info);
        ArgumentNullException.ThrowIfNull(value);
        
        Info = info;

        // Normalisation is done here, I always want to
        // have a valid Script
        Sql = value.ReplaceLineEndings("\n")
                   .Trim();

        // The hash should apply AFTER the normalisation to be sure
        // line endings and white characters don't pollute the hash
        Hash = Convert.ToHexStringLower(
            SHA256.HashData(Encoding.UTF8.GetBytes(Sql))
        );
    }

    #endregion

    #region Properties

    public string Hash { get; }
    public ScriptInfo Info { get; }
    public string Sql { get; }

    #endregion
}