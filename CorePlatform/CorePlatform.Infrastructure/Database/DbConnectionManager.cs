using System;
using System.Data;
using Microsoft.Data.SqlClient;

namespace CorePlatform.Infrastructure.Database
{
    /// <summary>
    /// DB 커넥션 풀 관리 — 단일 연결 문자열 기반 SqlConnection 팩토리
    /// </summary>
    public class DbConnectionManager
    {
        private readonly string _connectionString;
        private static readonly object _lock = new();

        public DbConnectionManager(string connectionString)
        {
            if (string.IsNullOrWhiteSpace(connectionString))
                throw new ArgumentNullException(nameof(connectionString));
            _connectionString = connectionString;
        }

        public IDbConnection CreateConnection()
        {
            var conn = new SqlConnection(_connectionString);
            conn.Open();
            return conn;
        }

        public IDbConnection CreateReadOnlyConnection()
        {
            // 읽기 전용 커넥션 — ApplicationIntent=ReadOnly 추가
            var builder = new SqlConnectionStringBuilder(_connectionString)
            {
                ApplicationIntent = ApplicationIntent.ReadOnly
            };
            var conn = new SqlConnection(builder.ConnectionString);
            conn.Open();
            return conn;
        }

        public bool TestConnection()
        {
            try
            {
                using var conn = CreateConnection();
                return conn.State == ConnectionState.Open;
            }
            catch (SqlException)
            {
                return false;
            }
        }

        public string GetServerInfo()
        {
            using var conn = (SqlConnection)CreateConnection();
            using var cmd = new SqlCommand("SELECT @@VERSION", conn);
            return cmd.ExecuteScalar()?.ToString() ?? "unknown";
        }
    }
}
