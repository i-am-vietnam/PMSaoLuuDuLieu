# Các quyết định triển khai

## P8 — 13/12/2026

ManifestStore.ReadFileAsync dùng chung bộ deserialize/validate chặt với reader P4, nhưng không mở BackupStoreSession, writer.lock hay SQLite để đọc manifest. RestoreService/RestoreForm dùng model preview/result riêng, không lưu catalog/journal restore song song. File nhận đi qua staging GUID CreateNew trong restore root, flush(true), đóng writer, mở lại hash + so bytes với bản đích đang giữ ổn định, rename no-replace, kiểm identity/hash final. Lỗi/hủy giữ file dở và báo từng mapping, không sửa/xóa nguồn hoặc kho. Bản đích thiếu/khác không thay bằng đường cùng tên.

Root mới/trống và mọi parent nhận có lease no-reparse; kiểm identity nguồn/kho cả root sau CreateNew và từng parent trước ghi/rename. Hai test race thật đã bắt được nguồn đổi tên vào restore root/nhánh con; đã sửa test-first. WindowsPathGuard kiểm root tách khỏi cả nguồn cũ/đích, source cũ vắng không ngăn restore; thư mục cha của root mới phải tồn tại. Bộ lọc một file/cây con dùng ranh giới thành phần, OrdinalIgnoreCase và normalize slash. Không ghi đè khi xuất hiện file cạnh tranh.

Schema2 phần thêm trường tùy chọn OmittedSourceRelativePaths: lấy operations/mappings trừ mapping thực xuất, validate không traversal/rooted/lặp/giao mapping. Không đổi owner/schemaDB. P8 đọc được schema2 cũ thiếu field; binary P7 cũ dùng UnmappedMemberHandling.Disallow có thể từ chối manifest mới có field thêm, nên dùng P8 để đọc các publication mới. Không sửa manifest đã công bố trước đó. Partial luôn được trình bày là job chưa đầy đủ; AllSelectedFilesRestored khác IsComplete của toàn job và khác baseline/cleanup.

Manifest mới tự chứa danh sách thiếu, không phụ thuộc catalog để restore. Advisory catalog chỉ đọc khi cần: không WAL thì đọc immutable snapshot P7 để nhận job/location pending; có WAL thì cảnh báo và restore độc lập, không checkpoint WAL gốc. Legacy partial thiếu danh sách có thể dùng bản DB+WAL scratch P7 để lấy operations cùng JobId/PlanDigest/SourceRootId, kho gốc vẫn không đổi. Catalog mất/bận/hỏng không chặn bytes restore: báo cần đối soát; nếu danh sách legacy không đủ thì OmittedPathsKnown=false và cảnh báo rõ. Không tự quét nguồn cũ để suy diễn đường thiếu.

Metadata áp trên chính handle staging sở hữu: LastWriteUtc và Archive/Hidden/ReadOnly/NotContentIndexed; cảnh báo giới hạn ACL/ADS/EFS/hardlink/thời gian khác. Dung lượng và giới hạn FAT32 kiểm trước staging; lỗi thực I/O vẫn có thể xảy ra, giữ file dở. UI chỉ await worker, progress có kiểm form còn sống, FormClosing cancel rồi đóng sau Task; không tự mở UI khi test.

Git ngoại lệ user: baseline P1–P7 commit/push trước sửa P8, nhánh main, remote i-am-vietnam/PMSaoLuuDuLieu. Sửa ignore Backup*/ thành /Backup*/ vì template đã vô tình bỏ source Infrastructure/Backup; thêm .smartbackup/ mọi cấp. Không commit bin/obj/.vs/TestResults/*.user/secret/user data. Dùng safe.directory đúng path trên từng lệnh khi tài khoản sandbox/Windows khác owner, không đổi global. Không force/amend/rewrite. Sau push P8, hash/push thực tế được lưu vào báo cáo qua commit tài liệu riêng để tránh báo cáo tự tham chiếu hash của chính nó.

## P7 — 12/12/2026

Recovery chỉ Inspect khi chọn/mở đích đã biết. Không tự tiếp tục copy, nhận file, đổi tên, xóa hay chuyển nguồn khi khởi động. Có job chưa đầy đủ, WAL, location mất hoặc cleanup đang chờ thì khóa backup mới; planner vẫn giữ chẩn đoán Conflict P6 khi baseline bị sửa. Các hành động ghi lấy writer.lock, bind identity root vừa Inspect trước bất kỳ ghi nào và giữ root lease suốt phiên. Mọi caller async dùng await using/DisposeAsync.

Schema DB v3 bổ sung key/metadata nguồn, identity staging, PreviousMappingId và Resolution vào Operations; RecoveryResolved/PartialManifestId vào Jobs; RecoveryAcknowledged vào ContentLocations. Không thêm bảng trạng thái hay đổi owner.json schema 1. Migration v1→v2→v3 có test dữ liệu cũ. Operation v2 thiếu key/identity staging không đủ bằng chứng nhận/bỏ staging; chỉ giữ và đánh dấu mồ côi. Khi resume/adopt, kiểm identity, flush thiết bị thành công, đóng writer rồi đọc hash toàn file bằng handle ổn định trước StagingVerified/rename/mapping. Discard dùng đúng đường staging theo OperationId và handle đúng identity, không xóa theo path từ catalog tùy ý.

SQLite có thể dựng/sửa SHM ngay khi đọc WAL; test tree hash đã bắt được. Inspect vì vậy giữ DB/sidecars gốc không cho ghi/xóa cùng reader trên writer.lock, sao DB+WAL vào thư mục temp GUID CreateNew có marker riêng và để SQLite dựng index/checkpoint chỉ trên bản tạm. Kiểm header/frame boundary và đối chiếu số frame SQLite xác nhận/checkpoint bằng toàn file; không chấp nhận im lặng bỏ tail lỗi/chưa commit. Chỉ hành động Đối soát kho được xác nhận mới mở catalog gốc ghi và SQLite checkpoint WAL hợp lệ. Không xóa/bỏ qua WAL/SHM gốc, không tự áp dụng page WAL. WAL có tail cũ/chưa commit/hỏng mà không xác nhận đủ bị chặn để kiểm tra thủ công; đây là giới hạn bảo thủ về khả dụng. Rollback journal còn bytes cũng bị chặn. Cơ sở: [định dạng WAL](https://www.sqlite.org/fileformat2.html#walformat), [kết quả wal_checkpoint](https://www.sqlite.org/pragma.html#pragma_wal_checkpoint).

Snapshot temp không là nguồn trạng thái recovery; hành động luôn mở lại catalog gốc và xác minh lại đĩa. Dọn snapshot chỉ đúng năm tên cố định trong temp GUID do instance tạo, kiểm marker/token và absolute boundary, Directory.Delete không đệ quy. Không có File.Delete đường nguồn hay đường từ catalog. Crash của chính Inspect có thể để lại snapshot temp; chưa tự quét/xóa snapshot cũ.

Manifest phần là schema 2, IsPartial=true, PublicationId khác rỗng, ScanComplete=false, Errors nêu job chưa đầy đủ, tên JobId.partial.PublicationId.json. Dùng ManifestStore P4 flush+rename no-replace, đọc lại validate/đối chiếu rồi mới ghi PartialManifestId/RecoveryResolved vào catalog. Chỉ mapping đã commit và bản đích vừa xác minh toàn hash/identity được xuất. Location thiếu/khác phải được người dùng xác nhận Invalid rồi mới loại, kèm lỗi. Full ManifestDurable vẫn 0 và trạng thái Failed/Cancelled không đổi; manifest cũ không bị ghi đè. Lỗi sau publication nhưng trước catalog giữ job chưa đối soát và bản manifest phần như chứng cứ; lần thử sau có PublicationId mới.

Chưa cho mapping của job chưa đầy đủ làm baseline, kể cả sau đối soát. SPEC định nghĩa baseline từ lần sao lưu thành công; trộn partial vào lịch sử cần quy tắc chọn theo từng file, ngăn location bị bỏ khỏi manifest vẫn làm baseline, bảo toàn PreviousMappingId/current-baseline CAS và báo riêng các đường chưa sao lưu. Chọn giữ chính sách P6: BackupVerified + ManifestDurable=1 theo SourceRootId/path. RecoveryResolved chỉ gỡ cổng công việc đang chờ, không đổi nghĩa thành công. Test explicit recovery/partial kiểm BaselineHistory.Latest vẫn null. Lần backup mới vẫn có thể reuse nội dung đã tồn tại sau so bytes/hash mới; không suy ra baseline hay quyền cleanup từ partial.

Cleanup/quarantine chỉ Inspect identity/hash hiện trạng và không cung cấp action đổi nguồn. Test ba dòng cleanup dùng journal fixture + file thật, chưa phải chứng cứ crash native hai volume/hoàn tác P9. UI FormClosing yêu cầu hủy và đóng sau task kết thúc; không Wait/Result trên UI. Không tự mở UI khi triển khai/test.

## P6 — 12/12/2026

Baseline lấy từ mapping của job BackupVerified, ManifestDurable=1 theo (SourceRootId, SourceRelativePath OrdinalIgnoreCase). CatalogSequence đọc từ Jobs.rowid thể hiện thứ tự tạo job trong kho một writer, không phụ thuộc đồng hồ hệ thống. PreviousMappingId được kiểm với baseline hiện hành trong chính transaction location/mapping/journal. Không sửa mapping cũ, không xóa file đích khi nguồn thiếu. Schema v2 đã có PreviousMappingId và LocationState.Invalid nên không có migration mới; owner.json không đổi.

PlanningService đọc snapshot catalog P4, kiểm bản baseline bằng identity/hash từ handle ổn định kể cả khi length không thuộc nguồn hiện tại. Plan/digest giữ evidence baseline và PreviousMappingId. Đích khác baseline -> Conflict ưu tiên trước dedup/version; thiếu bản hoặc không đủ chứng cứ -> Blocked. Nguồn đổi và đích nguyên -> phiên bản mới hoặc dùng lại đúng bytes đã có, rồi thêm mapping liên kết. Mọi reuse vẫn so bytes mới trong executor. Sau preview, executor kiểm lại baseline trước mở phiên ghi và trong writer lock, rồi giữ handle bản baseline đến hết mapping commit. Sửa ngoài được phát hiện lúc chạy làm location Invalid và operation/job Conflict; preview chỉ đánh dấu cần xem xét trong plan, không ghi catalog.

Test thực tế cho thấy SQLite ReadOnly vẫn có thể tạo WAL/SHM. Preview vì vậy mở URI immutable=1, Mode=ReadOnly và query_only, sau khi giữ DB/sidecars bằng handle không share Write/Delete và reader trên writer.lock hiện hữu. Không tạo lock; writer đang bận hoặc WAL/journal còn bytes thì từ chối preview, không checkpoint, không migrate. Không dùng immutable để bỏ qua WAL chưa áp dụng. Tài liệu chính thức: [URI immutable](https://www.sqlite.org/uri.html), [WAL read-only](https://www.sqlite.org/wal.html), [Data Source hỗ trợ URI](https://learn.microsoft.com/en-us/dotnet/standard/data/sqlite/connection-strings). Kho v1 cần được xử lý qua luồng mở ghi có xác nhận/migration P4; preview không tự sửa version.

Sửa review P5: executor có catch Exception bên trong scope session, trước DisposeAsync, để ghi operation đang chạy và job Failed hoặc NeedsRecovery, kèm tên loại exception và message. ObjectDisposed/exception lập trình không còn bị SafeCopyService gộp vào lỗi copy thông thường; lỗi trạng thái cũng xuất trong kết quả. Không hoàn tất job, không rollback bằng xóa file, mappings đã commit vẫn giữ. Catch ở finalization cũng bao quát exception ngoài whitelist. Các trạng thái terminal đã có giữ quy tắc journal P4; nếu không thể ghi trạng thái do DB/journal hỏng thì báo rõ lỗi ghi, không báo thành công. Tiếp tục await using, không gọi Dispose sync trên UI.

## P5 — 12/12/2026

SafeCopyService/BackupExecutor dùng đúng session/catalog/journal/ManifestStore P4, không dependency mới và không cơ chế trạng thái bền vững khác. Plan giữ root identity từ scan; executor kiểm lại trước mở kho và mỗi commit. Một writer, một luồng commit, dependency chỉ dùng primary đã MappingCommitted.

Nguồn mở đọc share Read, giữ đến sau transaction mapping. CopyIntent commit trước staging CreateNew. Buffer 1 MiB từ ArrayPool, SHA-256 tính trên bytes đọc nguồn; flush(true), đóng writer, đọc hash staging, rename không overwrite, đọc hash final và kiểm đúng staging identity trước FileCommitted/mapping. Giữ staging read handle share Read|Delete, không Write, suốt rename và final verification. Parent leases no-reparse được giữ suốt thao tác. Tên bị chiếm thử phiên bản tối đa 10 lần; lỗi rename mà staging đã rời vị trí là NeedsRecovery, không coi như chỉ trùng tên.

ReuseExisting/ReusePlanned phải so bytes và hash lại khi chạy. Candidate không còn khớp yêu cầu quét/xác nhận lại; không tự tăng dung lượng ghi ngoài kế hoạch đã duyệt. Location cũ khác identity/key bị từ chối, đối soát/baseline chi tiết để P6/P7. Staging không làm ứng viên.

Cuối job dùng PublishAsync P4 (flush + rename), ReadAsync validate, đối chiếu đầy đủ manifest/catalog rồi transaction ghi BackupVerified + ManifestDurable=1. Lỗi manifest/transaction giữ ManifestDurable=0, job chưa hoàn tất, mappings đã commit không bị xóa. Manifest chẩn đoán job lỗi không cấp quyền cleanup. Không có API dọn nguồn trong executor.

UI chỉ gọi executor sau nút Sao lưu và Yes/No xác nhận số file mới/byte/roots. Xem trước không tạo kho. Executor dùng await using để DisposeAsync; UI không gọi Dispose sync đang chờ session gate. Test gate bận kiểm DisposeAsync trả quyền điều khiển cho caller trước khi gate nhả. Hủy/lỗi giữ staging/final dở, không tự xóa; recovery thực sự để P7. Không tuyên bố mọi crash/mất điện được xử lý trong P5.

## P4 — 12/12/2026

### Dependency và khóa phiên bản

Chọn **Microsoft.Data.Sqlite 11.0.1**, bản ổn định mới nhất được nuget.org công bố tại thời điểm kiểm tra, tương thích net10.0/net10.0-windows. Dùng ADO.NET trực tiếp, không thêm EF/ORM. Nguồn chính thức: [package 11.0.1 và frameworks/dependencies](https://www.nuget.org/packages/Microsoft.Data.Sqlite/11.0.1), [Microsoft.Data.Sqlite.Core 11.0.1](https://www.nuget.org/packages/Microsoft.Data.Sqlite.Core/11.0.1).

`Directory.Packages.props` bật Central Package Management, giữ nguyên version bốn dependency test P1 và thêm SQLite; csproj không còn version riêng. `packages.lock.json` của cả năm project khóa resolved version/content hash, kể cả dependency native bắc cầu. Restore thực tế lấy Microsoft.Data.Sqlite/Core 11.0.1, SQLitePCLRaw 3.0.5, SQLite 3.53.4. Kiểm chứng lại bằng `dotnet restore SmartBackupMove.sln --locked-mode`. Không cài SQLite hoặc SDK vào hệ thống. [Tài liệu CPM](https://learn.microsoft.com/en-us/nuget/consume-packages/central-package-management).

### SQLite, transaction và phiên kho

SQLite API chạy trên worker, serialize theo phiên kho; không dựa vào tên Async của ADO.NET để cho rằng I/O bất đồng bộ. [Microsoft ghi rõ async SQLite thực thi đồng bộ](https://learn.microsoft.com/en-us/dotnet/standard/data/sqlite/async). Bật foreign_keys=ON, journal_mode=WAL, synchronous=FULL trên connection sản phẩm; không pooling để không giữ file sau đóng phiên.

Schema v1 gồm sáu bảng SPEC và SchemaInfo. Migration v2 bổ sung index theo content/root/path/identity và cột Jobs.ManifestDurable mặc định 0; transaction giữ dữ liệu v1. Probe schema bằng connection ReadOnly trước khi mở ReadWrite/đổi journal mode; version cao hơn 2 hoặc DB lạ thiếu SchemaInfo bị từ chối. Không có migration hạ cấp hoặc tự tái tạo DB lỗi.

Mapping/location/operation state và job status cập nhật cùng transaction. FK, UNIQUE theo root/path hoặc job/source và trigger kiểm location Committed/cùng key/cùng job/root/operation; ContentKey index không UNIQUE. SourceMappings bất biến, phiên bản mới dùng PreviousMappingId. SQLite transaction không bao gồm filesystem side effect. Journal chỉ trả về sau commit; lỗi commit không cho caller tiếp tục.

Sau review, unique index đường dẫn dùng collation `WINDOWS_PATH` đăng ký bằng StringComparer.OrdinalIgnoreCase; không dựa vào NOCASE mặc định của SQLite vốn chỉ xử lý ASCII. Cả probe và connection ghi đều đăng ký collation. Công cụ bên ngoài muốn ghi vào các bảng có index này phải đăng ký cùng collation; thiếu sẽ lỗi, không âm thầm dùng luật khác. Metadata nofollow được kiểm trên chính handle giữ đến cuối phiên. Trước mở ghi SQLite, tạo mới nếu thiếu và giữ no-delete handle cho wal/shm/journal để không bị chiếm bằng link giữa kiểm tra và mở file.

`BackupStoreSession.OpenForBackupAsync` là factory duy nhất, constructor private. Giữ lease no-reparse từ volume đến root/thư mục quản lý và writer.lock FileShare.None suốt phiên; DisposeAsync cho caller async. Marker là hợp đồng P2 nguyên vẹn: StoreId GUID khác rỗng, SchemaVersion=1, CreatedUtc offset 0, MachineName không rỗng. Version owner 1 khác version DB 2. `.smartbackup` lạ bị từ chối trước khi tạo lock hoặc thư mục con; không ghi đè marker.

Chỉ các test gọi API ghi kho trong P4. PlanningService/WinForms/FileScanner không tham chiếu catalog/session/manifest writer; xem trước không tạo `.smartbackup`. Nối coordinator sao lưu và công bố manifest vào catalog thuộc P5. P4 không đặt ManifestDurable=1 và không cấp quyền cleanup; bảng trạng thái Core mô tả cả nhánh tương lai nhưng journal không tự cấp CleanupEligible. Token/xác minh mới và quarantine thuộc P9.

### Manifest

Schema 1 chứa request/plan, root identities, UTC/mode/scan/errors và mọi mapping nguồn, key, actual destination, verification, original metadata. Dùng record có required fields và validate lại khi đọc/ghi; không suy ra tên nguồn từ location. Reader chặn schema/enum/key sai, field thiếu/null, JSON property lặp, path traversal/rooted/device/ADS/reserved name, mapping nguồn trùng và destination thuộc `.smartbackup`.

Reader chỉ đọc file JobId.json dưới manifests của phiên kho, không mở đường dẫn dữ liệu lấy từ JSON. Giới hạn 128 MiB/depth 32 để từ chối input vượt khả năng đọc hiện tại với lỗi rõ; benchmark và định dạng lớn hơn để P10 nếu cần. Writer UTF-8 qua file .tmp CreateNew, FlushAsync + Flush(true), rồi File.Move overwrite:false trong cùng manifests. Hủy/lỗi không công bố final; temp dở giữ cho recovery P7. Flush/rename không phải cam kết sống sót mọi lỗi thiết bị/mất điện. Không xóa dữ liệu để xử lý lỗi.

Sau review, chặn thêm collision file–thư mục ở cả source và destination, và một destination dùng chung phải có cùng ContentKey. Nhiều nguồn khác tên vẫn có thể dùng chung đúng một location/content.

## P9 — Quarantine và hoàn tác

Move là bước xác nhận riêng sau backup đầy đủ theo §5.3; không sửa Mode lịch sử trong job/manifest bất biến. CleanupRequest hiện hành bắt buộc Move + digest + danh sách đã duyệt + UTC còn hạn 15 phút. SchemaDB 4 thêm UndoRelativePath, ErrorCode, UndoConfirmedUtc vào CleanupOperations bằng migration transaction; không đổi owner.json schema1. Test migration bảo toàn dữ liệu v1/v2/v3.

StableFileSession giữ DELETE|GENERIC_READ/share READ cho nguồn và read/share READ cho đích, root/parent no-reparse leases. Token in-memory một lần, không serialize, hết hiệu lực khi đóng phiên. Hash và bytes so lại trên chính handle này. Intent SQLite synchronous FULL commit trước SetFileInformationByHandle(FileRenameInfo, ReplaceIfExists=false); không dùng File.Move/Delete cho nguồn. Undo cũng native no-replace, ghi UndoIntent trước rename, cho user xác nhận hiện trạng sau gián đoạn; không tự tiếp tục khi mở app.

MVP chỉ chấp nhận quarantine ngoài cả cây nguồn và đích, parent có sẵn, marker gắn StoreId/source/quarantine identities, GUID OperationId/content. Đường hoàn tác khác chỉ bên trong source root và ngoài .smartbackup. Không có tự xóa quarantine hay nguồn rỗng. CleanupIntent chưa rename được user xác minh nguồn còn đúng rồi ghi nhận, không tái sử dụng quyền cũ; file khác chiếm target quarantine được giữ nguyên.

MoveFeatures.MoveFeatureVerified cố định false: hai test root người dùng cấp đều thiếu. Không tạo/mount/format root hoặc ổ. Bộ native hai volume có conditional Skip qua SBM_TEST_SRC_ROOT/DST_ROOT và chỉ tạo GUID child có marker khi roots sẵn có/khác volume/NTFS. Native primitive một volume, negative preflight và undo fixture không thay bằng chứng hai volume. Chưa mở UI. Muốn xét mở gate phải chạy thật toàn bộ ca native, review và xác minh lại trên máy này; không bật chỉ vì build hoặc test khác pass.