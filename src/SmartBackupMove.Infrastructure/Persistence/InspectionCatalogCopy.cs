using System.Buffers.Binary;
using Microsoft.Data.Sqlite;

namespace SmartBackupMove.Infrastructure.Persistence;

// Snapshot tạm chỉ để SQLite đọc WAL mà không sửa SHM của kho. Không là trạng thái recovery.
internal sealed class InspectionCatalogCopy : IDisposable
{
    private readonly string token=Guid.NewGuid().ToString("N");
    private readonly string directory=Path.Combine(Path.GetTempPath(),"SmartBackupMove.Inspect."+Guid.NewGuid().ToString("N"));
    internal string DatabasePath => Path.Combine(directory,"catalog.db");
    private long expectedFrames;
    internal static InspectionCatalogCopy Create(string source,CancellationToken ct)
    {
        var copy=new InspectionCatalogCopy();
        SmartBackupMove.Infrastructure.Windows.NativeMethods.CreateNewDirectory(copy.directory);
        try
        {
            using(var marker=copy.NewFile(".smartbackup-inspection-owner")) marker.Write(System.Text.Encoding.UTF8.GetBytes(copy.token));
            foreach(var suffix in new[]{"","-wal"})
            {
                using var output=copy.NewFile("catalog.db"+suffix);
                using var input=new FileStream(source+suffix,FileMode.Open,FileAccess.Read,FileShare.Read);
                var buffer=new byte[64*1024]; int count;
                while((count=input.Read(buffer))!=0) {ct.ThrowIfCancellationRequested(); output.Write(buffer,0,count);}
                output.Flush(true);
            }
            using(var index=copy.NewFile("catalog.db-shm")) { } // SQLite dựng index trong bản tạm, không dùng SHM kho.
            using(var wal=new FileStream(copy.DatabasePath+"-wal",FileMode.Open,FileAccess.Read,FileShare.Read))
            {
                Span<byte> header=stackalloc byte[32]; wal.ReadExactly(header);
                var magic=BinaryPrimitives.ReadUInt32BigEndian(header);
                var pageSize=BinaryPrimitives.ReadUInt32BigEndian(header[8..]);
                if(magic is not (0x377f0682 or 0x377f0683) || BinaryPrimitives.ReadUInt32BigEndian(header[4..])!=3007000 ||
                    pageSize<512 || pageSize>65536 || (pageSize&(pageSize-1))!=0 || (wal.Length-32)%(24+pageSize)!=0)
                    throw new IOException("WAL header/frame bị hỏng hoặc bị cắt; giữ nguyên kho để kiểm tra thủ công.");
                copy.expectedFrames=(wal.Length-32)/(24+pageSize);
            }
            return copy;
        }
        catch {copy.Dispose(); throw;}
    }
    internal void ValidateWithSqlite(SqliteConnection connection)
    {
        // SQLite tự kiểm salt/checksum trên bản tạm. Không chấp nhận âm thầm bỏ tail lỗi
        // hay chưa commit: số frame đọc/checkpoint phải bằng toàn WAL đã sao chụp.
        using var command=connection.CreateCommand(); command.CommandText="PRAGMA wal_checkpoint(PASSIVE);";
        using var result=command.ExecuteReader();
        if(!result.Read() || result.GetInt64(0)!=0 || result.GetInt64(1)!=expectedFrames || result.GetInt64(2)!=expectedFrames)
            throw new IOException("WAL có frame không được SQLite xác nhận đầy đủ; giữ nguyên WAL/SHM, cần kiểm tra thủ công.");
    }
    private FileStream NewFile(string name)
    {
        return new FileStream(Path.Combine(directory,name),FileMode.CreateNew,FileAccess.ReadWrite,FileShare.ReadWrite,64*1024);
    }
    public void Dispose()
    {
        if(!Directory.Exists(directory)) return;
        var marker=Path.Combine(directory,".smartbackup-inspection-owner");
        if(File.ReadAllText(marker)!=token || !Path.GetFullPath(directory).StartsWith(Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
            throw new IOException("Marker/phạm vi snapshot tạm không khớp; không dọn.");
        // Chỉ 5 tên cố định bên trong thư mục GUID có marker do instance tạo, tuyệt đối không lấy path từ catalog.
        foreach(var name in new[]{"catalog.db","catalog.db-wal","catalog.db-shm","catalog.db-journal",".smartbackup-inspection-owner"})
            File.Delete(Path.Combine(directory,name));
        Directory.Delete(directory,recursive:false);
    }
}
