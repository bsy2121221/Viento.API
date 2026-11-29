using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Viento.DataAccess.Context;

namespace Viento.API.Controllers
{

        [Route("api/[controller]")]
        [ApiController]
        public class HealthController : ControllerBase
        {
            private readonly IDbContext _dbContext;
            private readonly IConfiguration _configuration;
            private readonly IWebHostEnvironment _environment;

            public HealthController(IDbContext dbContext, IConfiguration configuration, IWebHostEnvironment environment)
            {
                _dbContext = dbContext;
                _configuration = configuration;
                _environment = environment;
            }
            [HttpGet]
            public IActionResult Get()
            {
                return Ok(new
                {
                    status = "ok",
                    environment = _environment.EnvironmentName,
                    timestamp = DateTime.UtcNow,
                });
            }

            [HttpGet("database")]
            public async Task<IActionResult> GetDatabase(CancellationToken cancellationToken)
            {
                var connectionString = _configuration.GetConnectionString("DefaultConnection");
                if (string.IsNullOrWhiteSpace(connectionString))
                {
                    return StatusCode(503, new
                    {
                        status = "error",
                        database = "Not Configured",
                        message = "Set ConnectionStrings:DefaultConnection in appsettings.json or environment variables"
                    });
                }
                var connectionBuilder = new SqlConnectionStringBuilder(connectionString);
                // SQL Express is expected locally; only flag it when running outside Development (e.g. Azure).
                if (!_environment.IsDevelopment() && connectionBuilder.DataSource.Contains("SQLEXPRESS", StringComparison.OrdinalIgnoreCase))
                {
                    return StatusCode(503, new
                    {
                        status = "error",
                        database = "wrong_config",
                        server = connectionBuilder.DataSource,
                        catalog = connectionBuilder.InitialCatalog,
                        message = "App is using the local SQL Express connection from appsettings.json. Set ConnectionStrings__DefaultConnection in Azure App Service."
                    });
                }

                try
                {
                    await using var connection = (SqlConnection)_dbContext.CreateConnection();
                    await connection.OpenAsync(cancellationToken);
                    await using var command = connection.CreateCommand();
                    command.CommandText = "SELECT 1";
                    await command.ExecuteScalarAsync(cancellationToken);

                    var builder = new SqlConnectionStringBuilder(connectionString);

                    return Ok(new
                    {
                        status = "ok",
                        database = "connected",
                        server = builder.DataSource,
                        catalog = builder.InitialCatalog
                    });
                }
                catch (Exception ex)
                {


                    var builder = new SqlConnectionStringBuilder(connectionString);
                    var sqlError = ex as SqlException ?? ex.InnerException as SqlException;

                    return StatusCode(503, new
                    {
                        status = "error",
                        database = "connection_failed",
                        server = builder.DataSource,
                        catalog = builder.InitialCatalog,
                        sqlErrorNumber = sqlError?.Number,
                        message = _environment.IsDevelopment()
                            ? ex.Message
                            : sqlError?.Number switch
                            {
                                18456 => "SQL login failed. Check username and password in the App Service connection string.",
                                4060 => "Cannot open database. Verify the database name exists on the SQL server.",
                                -2 or 53 or 11001 => "Network or firewall issue. Allow Azure services on the SQL server firewall.",
                                _ => "Unable to connect to the database. Check Azure App Service connection string and SQL firewall."
                            }
                    });
                }
            }
        }
}
