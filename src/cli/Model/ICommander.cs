using Microsoft.Extensions.CommandLineUtils;

namespace cli.Model
{
    public interface ICLICommand
    {
         CommandLineApplication Integrate(CommandLineApplication rootApp);
    }
}