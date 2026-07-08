using System;
using System.Data;

namespace CorePlatform.Infrastructure.Database
{
    /// <summary>
    /// UnitOfWork 패턴 — 트랜잭션 경계 관리
    /// </summary>
    public class UnitOfWork : IDisposable
    {
        private readonly IDbConnection _connection;
        private IDbTransaction _transaction;
        private bool _disposed;

        public IDbConnection Connection => _connection;
        public IDbTransaction Transaction => _transaction;

        public UnitOfWork(DbConnectionManager dbManager)
        {
            _connection = dbManager.CreateConnection();
            _transaction = _connection.BeginTransaction();
        }

        public void Commit()
        {
            try
            {
                _transaction.Commit();
            }
            catch (Exception)
            {
                Rollback();
                throw;
            }
            finally
            {
                _transaction.Dispose();
                _transaction = _connection.BeginTransaction();
            }
        }

        public void Rollback()
        {
            try
            {
                _transaction?.Rollback();
            }
            catch (Exception ex)
            {
                // 롤백 실패 — 로깅 후 무시
                Console.Error.WriteLine($"[UnitOfWork] Rollback 실패: {ex.Message}");
            }
        }

        public void Dispose()
        {
            if (!_disposed)
            {
                _transaction?.Dispose();
                _connection?.Dispose();
                _disposed = true;
            }
            GC.SuppressFinalize(this);
        }
    }
}
