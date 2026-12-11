using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Q.Sock.Server.Data;

namespace Q.Sock.Server.Modules;

internal sealed class PluginDatabase(ChatDbContext db) : IPluginDatabase
{
    public DbConnection Connection => db.Database.GetDbConnection();
}
