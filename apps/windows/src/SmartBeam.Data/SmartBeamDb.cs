using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using SmartBeam.Link;

namespace SmartBeam.Data;

/// <summary>
/// Offline-first local database (SQLite). Schema documented in docs/data-schema.md; this schema is also the
/// integration contract for the AutoDCL workshop management software (read-only views recommended).
/// </summary>
public sealed class SmartBeamDb : IPairedDeviceStore
{
    public const int SchemaVersion = 1;
    private readonly string _cs;
    public string DataDirectory { get; }

    public SmartBeamDb(string dataDirectory)
    {
        DataDirectory = dataDirectory;
        Directory.CreateDirectory(dataDirectory);
        Directory.CreateDirectory(ImagesDirectory);
        _cs = new SqliteConnectionStringBuilder { DataSource = Path.Combine(dataDirectory, "smartbeam.db"), ForeignKeys = true }.ToString();
        Migrate();
    }

    public string ImagesDirectory => Path.Combine(DataDirectory, "images");

    public static string DefaultDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AutoDCL", "SmartBeamPro");

    private SqliteConnection Open()
    {
        var c = new SqliteConnection(_cs);
        c.Open();
        return c;
    }

    private void Migrate()
    {
        using var c = Open();
        Exec(c, "PRAGMA journal_mode=WAL;");
        Exec(c, """
            CREATE TABLE IF NOT EXISTS schema_info(version INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS customers(id INTEGER PRIMARY KEY, name TEXT NOT NULL, phone TEXT, email TEXT, notes TEXT);
            CREATE TABLE IF NOT EXISTS vehicles(
              id INTEGER PRIMARY KEY, customer_id INTEGER REFERENCES customers(id) ON DELETE SET NULL,
              vin TEXT, plate TEXT, manufacturer TEXT, model TEXT, model_year INTEGER, headlamp_technology TEXT, traffic_side TEXT,
              left_height_mm REAL, right_height_mm REAL, left_lateral_mm REAL, right_lateral_mm REAL,
              target_inclination_percent REAL, target_source TEXT, applicable_rules TEXT,
              requires_diag_aiming_mode INTEGER, special_aiming_notes TEXT, created TEXT);
            CREATE TABLE IF NOT EXISTS devices(device_id TEXT PRIMARY KEY, model TEXT, name TEXT, secret_protected BLOB, paired_at TEXT, revoked INTEGER DEFAULT 0);
            CREATE TABLE IF NOT EXISTS calibrations(
              id TEXT PRIMARY KEY, device_id TEXT, lens_id TEXT, station TEXT, created TEXT, operator TEXT, version TEXT,
              residual_mm REAL, markers INTEGER, pose_pitch REAL, pose_roll REAL, origin TEXT, intrinsics_verified INTEGER,
              valid_hours REAL, data_json TEXT, steps_json TEXT);
            CREATE TABLE IF NOT EXISTS inspections(
              id INTEGER PRIMARY KEY, vehicle_id INTEGER REFERENCES vehicles(id), created TEXT, technician TEXT, workshop TEXT,
              rule_id TEXT, rule_json TEXT, station_json TEXT, calibration_id TEXT, notes TEXT, origin TEXT, status TEXT, signature_name TEXT);
            CREATE TABLE IF NOT EXISTS measurements(
              id INTEGER PRIMARY KEY, inspection_id INTEGER REFERENCES inspections(id) ON DELETE CASCADE, created TEXT,
              lamp TEXT, beam TEXT, phase TEXT, inclination_percent REAL, uncertainty_percent REAL, horizontal_deg REAL,
              uncertainty_horizontal_deg REAL, cutoff_tilt_deg REAL, sharpness_index REAL, outcome TEXT, summary TEXT, origin TEXT,
              analysis_json TEXT, image_path TEXT);
            CREATE TABLE IF NOT EXISTS settings(key TEXT PRIMARY KEY, value TEXT);
            CREATE TABLE IF NOT EXISTS audit_log(id INTEGER PRIMARY KEY, ts TEXT, actor TEXT, action TEXT, detail TEXT);
            CREATE INDEX IF NOT EXISTS ix_meas_insp ON measurements(inspection_id);
            CREATE INDEX IF NOT EXISTS ix_insp_vehicle ON inspections(vehicle_id);
            """);
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM schema_info";
        if (Convert.ToInt64(cmd.ExecuteScalar()) == 0) Exec(c, $"INSERT INTO schema_info(version) VALUES ({SchemaVersion})");
    }

    private static void Exec(SqliteConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static SqliteCommand Cmd(SqliteConnection c, string sql, params (string, object?)[] p)
    {
        var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (k, v) in p) cmd.Parameters.AddWithValue(k, v ?? DBNull.Value);
        return cmd;
    }

    private static string D(DateTimeOffset d) => d.ToString("O");
    private static DateTimeOffset PD(object o) => o is string s && DateTimeOffset.TryParse(s, out var d) ? d : default;
    private static double? ND(object o) => o is DBNull ? null : Convert.ToDouble(o);
    private static string S(object o) => o as string ?? "";

    // ---------------- Customers & vehicles ----------------
    public long SaveCustomer(Customer x)
    {
        using var c = Open();
        if (x.Id == 0)
        {
            using var cmd = Cmd(c, "INSERT INTO customers(name,phone,email,notes) VALUES($n,$p,$e,$no); SELECT last_insert_rowid();",
                ("$n", x.Name), ("$p", x.Phone), ("$e", x.Email), ("$no", x.Notes));
            x.Id = Convert.ToInt64(cmd.ExecuteScalar());
        }
        else
        {
            using var cmd = Cmd(c, "UPDATE customers SET name=$n,phone=$p,email=$e,notes=$no WHERE id=$id",
                ("$n", x.Name), ("$p", x.Phone), ("$e", x.Email), ("$no", x.Notes), ("$id", x.Id));
            cmd.ExecuteNonQuery();
        }
        return x.Id;
    }

    public List<Customer> Customers()
    {
        using var c = Open();
        using var cmd = Cmd(c, "SELECT id,name,phone,email,notes FROM customers ORDER BY name");
        using var r = cmd.ExecuteReader();
        var list = new List<Customer>();
        while (r.Read()) list.Add(new Customer { Id = r.GetInt64(0), Name = S(r[1]), Phone = S(r[2]), Email = S(r[3]), Notes = S(r[4]) });
        return list;
    }

    public long SaveVehicle(Vehicle v)
    {
        if (v.TargetInclinationPercent is not null && string.IsNullOrWhiteSpace(v.TargetSource))
            throw new InvalidOperationException("A target inclination requires a source (OEM service information, vehicle marking, or technician reference).");
        using var c = Open();
        var p = new (string, object?)[]
        {
            ("$cid", v.CustomerId), ("$vin", v.Vin.Trim().ToUpperInvariant()), ("$pl", v.Plate), ("$ma", v.Manufacturer), ("$mo", v.Model),
            ("$y", v.ModelYear), ("$t", v.HeadlampTechnology), ("$ts", v.TrafficSide), ("$lh", v.LeftLampHeightMm), ("$rh", v.RightLampHeightMm),
            ("$ll", v.LeftLampLateralMm), ("$rl", v.RightLampLateralMm), ("$ti", v.TargetInclinationPercent), ("$tsrc", v.TargetSource),
            ("$ar", v.ApplicableRules), ("$dm", v.RequiresDiagnosticAimingMode ? 1 : 0), ("$sn", v.SpecialAimingNotes), ("$cr", D(v.Created)), ("$id", v.Id),
        };
        if (v.Id == 0)
        {
            using var cmd = Cmd(c, """
                INSERT INTO vehicles(customer_id,vin,plate,manufacturer,model,model_year,headlamp_technology,traffic_side,left_height_mm,right_height_mm,
                  left_lateral_mm,right_lateral_mm,target_inclination_percent,target_source,applicable_rules,requires_diag_aiming_mode,special_aiming_notes,created)
                VALUES($cid,$vin,$pl,$ma,$mo,$y,$t,$ts,$lh,$rh,$ll,$rl,$ti,$tsrc,$ar,$dm,$sn,$cr); SELECT last_insert_rowid();
                """, p);
            v.Id = Convert.ToInt64(cmd.ExecuteScalar());
        }
        else
        {
            using var cmd = Cmd(c, """
                UPDATE vehicles SET customer_id=$cid,vin=$vin,plate=$pl,manufacturer=$ma,model=$mo,model_year=$y,headlamp_technology=$t,traffic_side=$ts,
                  left_height_mm=$lh,right_height_mm=$rh,left_lateral_mm=$ll,right_lateral_mm=$rl,target_inclination_percent=$ti,target_source=$tsrc,
                  applicable_rules=$ar,requires_diag_aiming_mode=$dm,special_aiming_notes=$sn WHERE id=$id
                """, p);
            cmd.ExecuteNonQuery();
        }
        return v.Id;
    }

    public List<Vehicle> Vehicles(string? search = null)
    {
        using var c = Open();
        using var cmd = Cmd(c, """
            SELECT id,customer_id,vin,plate,manufacturer,model,model_year,headlamp_technology,traffic_side,left_height_mm,right_height_mm,
                   left_lateral_mm,right_lateral_mm,target_inclination_percent,target_source,applicable_rules,requires_diag_aiming_mode,special_aiming_notes,created
            FROM vehicles WHERE $q IS NULL OR vin LIKE $q OR plate LIKE $q OR manufacturer LIKE $q OR model LIKE $q ORDER BY id DESC
            """, ("$q", string.IsNullOrWhiteSpace(search) ? null : "%" + search.Trim() + "%"));
        using var r = cmd.ExecuteReader();
        var list = new List<Vehicle>();
        while (r.Read())
            list.Add(new Vehicle
            {
                Id = r.GetInt64(0), CustomerId = r.IsDBNull(1) ? null : r.GetInt64(1), Vin = S(r[2]), Plate = S(r[3]), Manufacturer = S(r[4]), Model = S(r[5]),
                ModelYear = r.IsDBNull(6) ? null : r.GetInt32(6), HeadlampTechnology = S(r[7]), TrafficSide = S(r[8]),
                LeftLampHeightMm = r.GetDouble(9), RightLampHeightMm = r.GetDouble(10), LeftLampLateralMm = r.GetDouble(11), RightLampLateralMm = r.GetDouble(12),
                TargetInclinationPercent = ND(r[13]), TargetSource = S(r[14]), ApplicableRules = S(r[15]), RequiresDiagnosticAimingMode = r.GetInt64(16) != 0,
                SpecialAimingNotes = S(r[17]), Created = PD(r[18]),
            });
        return list;
    }

    // ---------------- Paired devices (IPairedDeviceStore) – secrets DPAPI-protected (CurrentUser) ----------------
    private static readonly byte[] Entropy = "AutoDCL.SmartBeam.DeviceSecret.v1"u8.ToArray();

    public PairedDevice? Get(string deviceId)
    {
        using var c = Open();
        using var cmd = Cmd(c, "SELECT device_id,model,name,secret_protected,paired_at FROM devices WHERE device_id=$d AND revoked=0", ("$d", deviceId));
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return null;
        var secret = ProtectedData.Unprotect((byte[])r[3], Entropy, DataProtectionScope.CurrentUser);
        return new PairedDevice(S(r[0]), S(r[1]), S(r[2]), secret, PD(r[4]));
    }

    public void Save(PairedDevice d)
    {
        using var c = Open();
        using var cmd = Cmd(c, "INSERT OR REPLACE INTO devices(device_id,model,name,secret_protected,paired_at,revoked) VALUES($d,$m,$n,$s,$p,0)",
            ("$d", d.DeviceId), ("$m", d.Model), ("$n", d.Name), ("$s", ProtectedData.Protect(d.Secret, Entropy, DataProtectionScope.CurrentUser)), ("$p", D(d.PairedAt)));
        cmd.ExecuteNonQuery();
        Audit("system", "device.paired", d.DeviceId);
    }

    public void Revoke(string deviceId)
    {
        using var c = Open();
        using var cmd = Cmd(c, "UPDATE devices SET revoked=1, secret_protected=zeroblob(1) WHERE device_id=$d", ("$d", deviceId));
        cmd.ExecuteNonQuery();
        Audit("technician", "device.revoked", deviceId);
    }

    public IReadOnlyList<PairedDevice> All() => DeviceRecords().Where(d => !d.Revoked).Select(d => Get(d.DeviceId)!).Where(d => d is not null).ToList();

    public List<DeviceRecord> DeviceRecords()
    {
        using var c = Open();
        using var cmd = Cmd(c, "SELECT device_id,model,name,paired_at,revoked FROM devices ORDER BY paired_at DESC");
        using var r = cmd.ExecuteReader();
        var list = new List<DeviceRecord>();
        while (r.Read()) list.Add(new DeviceRecord { DeviceId = S(r[0]), Model = S(r[1]), Name = S(r[2]), PairedAt = PD(r[3]), Revoked = r.GetInt64(4) != 0 });
        return list;
    }

    // ---------------- Calibrations ----------------
    public void SaveCalibration(CalibrationRecord x)
    {
        using var c = Open();
        using var cmd = Cmd(c, """
            INSERT OR REPLACE INTO calibrations(id,device_id,lens_id,station,created,operator,version,residual_mm,markers,pose_pitch,pose_roll,origin,
              intrinsics_verified,valid_hours,data_json,steps_json)
            VALUES($id,$d,$l,$s,$c,$o,$v,$r,$m,$pp,$pr,$or,$iv,$vh,$dj,$sj)
            """, ("$id", x.Id.ToString()), ("$d", x.DeviceId), ("$l", x.LensId), ("$s", x.Station), ("$c", D(x.Created)), ("$o", x.Operator), ("$v", x.Version),
            ("$r", double.IsNaN(x.ResidualMm) ? null : x.ResidualMm), ("$m", x.Markers), ("$pp", x.PosePitch), ("$pr", x.PoseRoll), ("$or", x.Origin),
            ("$iv", x.IntrinsicsVerified ? 1 : 0), ("$vh", x.ValidHours), ("$dj", x.DataJson), ("$sj", x.StepsJson));
        cmd.ExecuteNonQuery();
        Audit(x.Operator, "calibration.saved", $"{x.Id} device={x.DeviceId} residual={x.ResidualMm:0.00}mm origin={x.Origin}");
    }

    public List<CalibrationRecord> Calibrations()
    {
        using var c = Open();
        using var cmd = Cmd(c, "SELECT id,device_id,lens_id,station,created,operator,version,residual_mm,markers,pose_pitch,pose_roll,origin,intrinsics_verified,valid_hours,data_json,steps_json FROM calibrations ORDER BY created DESC");
        using var r = cmd.ExecuteReader();
        var list = new List<CalibrationRecord>();
        while (r.Read())
            list.Add(new CalibrationRecord
            {
                Id = Guid.Parse(S(r[0])), DeviceId = S(r[1]), LensId = S(r[2]), Station = S(r[3]), Created = PD(r[4]), Operator = S(r[5]), Version = S(r[6]),
                ResidualMm = ND(r[7]) ?? double.NaN, Markers = r.GetInt32(8), PosePitch = r.GetDouble(9), PoseRoll = r.GetDouble(10), Origin = S(r[11]),
                IntrinsicsVerified = r.GetInt64(12) != 0, ValidHours = r.GetDouble(13), DataJson = S(r[14]), StepsJson = S(r[15]),
            });
        return list;
    }

    // ---------------- Inspections & measurements ----------------
    public long SaveInspection(Inspection x)
    {
        using var c = Open();
        var p = new (string, object?)[]
        {
            ("$v", x.VehicleId), ("$c", D(x.Created)), ("$t", x.Technician), ("$w", x.Workshop), ("$ri", x.RuleId), ("$rj", x.RuleJson), ("$sj", x.StationJson),
            ("$cal", x.CalibrationId?.ToString()), ("$n", x.Notes), ("$o", x.Origin), ("$st", x.Status), ("$sig", x.SignatureName), ("$id", x.Id),
        };
        if (x.Id == 0)
        {
            using var cmd = Cmd(c, """
                INSERT INTO inspections(vehicle_id,created,technician,workshop,rule_id,rule_json,station_json,calibration_id,notes,origin,status,signature_name)
                VALUES($v,$c,$t,$w,$ri,$rj,$sj,$cal,$n,$o,$st,$sig); SELECT last_insert_rowid();
                """, p);
            x.Id = Convert.ToInt64(cmd.ExecuteScalar());
            Audit(x.Technician, "inspection.created", $"{x.Id} vehicle={x.VehicleId} origin={x.Origin}");
        }
        else
        {
            using var cmd = Cmd(c, """
                UPDATE inspections SET vehicle_id=$v,technician=$t,workshop=$w,rule_id=$ri,rule_json=$rj,station_json=$sj,calibration_id=$cal,notes=$n,
                  origin=$o,status=$st,signature_name=$sig WHERE id=$id
                """, p);
            cmd.ExecuteNonQuery();
        }
        return x.Id;
    }

    public List<Inspection> Inspections(long? vehicleId = null)
    {
        using var c = Open();
        using var cmd = Cmd(c, "SELECT id,vehicle_id,created,technician,workshop,rule_id,rule_json,station_json,calibration_id,notes,origin,status,signature_name FROM inspections WHERE $v IS NULL OR vehicle_id=$v ORDER BY created DESC", ("$v", vehicleId));
        using var r = cmd.ExecuteReader();
        var list = new List<Inspection>();
        while (r.Read())
            list.Add(new Inspection
            {
                Id = r.GetInt64(0), VehicleId = r.GetInt64(1), Created = PD(r[2]), Technician = S(r[3]), Workshop = S(r[4]), RuleId = S(r[5]), RuleJson = S(r[6]),
                StationJson = S(r[7]), CalibrationId = r.IsDBNull(8) ? null : Guid.Parse(S(r[8])), Notes = S(r[9]), Origin = S(r[10]), Status = S(r[11]), SignatureName = S(r[12]),
            });
        return list;
    }

    public long SaveMeasurement(MeasurementRecord m)
    {
        using var c = Open();
        using var cmd = Cmd(c, """
            INSERT INTO measurements(inspection_id,created,lamp,beam,phase,inclination_percent,uncertainty_percent,horizontal_deg,uncertainty_horizontal_deg,
              cutoff_tilt_deg,sharpness_index,outcome,summary,origin,analysis_json,image_path)
            VALUES($i,$c,$l,$b,$p,$inc,$u,$h,$uh,$t,$s,$o,$su,$or,$aj,$ip); SELECT last_insert_rowid();
            """, ("$i", m.InspectionId), ("$c", D(m.Created)), ("$l", m.Lamp), ("$b", m.Beam), ("$p", m.Phase), ("$inc", m.InclinationPercent),
            ("$u", m.UncertaintyPercent), ("$h", m.HorizontalDeg), ("$uh", m.UncertaintyHorizontalDeg), ("$t", m.CutoffTiltDeg), ("$s", m.SharpnessIndex),
            ("$o", m.Outcome), ("$su", m.Summary), ("$or", m.Origin), ("$aj", m.AnalysisJson), ("$ip", m.ImagePath));
        m.Id = Convert.ToInt64(cmd.ExecuteScalar());
        return m.Id;
    }

    public List<MeasurementRecord> Measurements(long inspectionId)
    {
        using var c = Open();
        using var cmd = Cmd(c, "SELECT id,inspection_id,created,lamp,beam,phase,inclination_percent,uncertainty_percent,horizontal_deg,uncertainty_horizontal_deg,cutoff_tilt_deg,sharpness_index,outcome,summary,origin,analysis_json,image_path FROM measurements WHERE inspection_id=$i ORDER BY created", ("$i", inspectionId));
        using var r = cmd.ExecuteReader();
        var list = new List<MeasurementRecord>();
        while (r.Read())
            list.Add(new MeasurementRecord
            {
                Id = r.GetInt64(0), InspectionId = r.GetInt64(1), Created = PD(r[2]), Lamp = S(r[3]), Beam = S(r[4]), Phase = S(r[5]),
                InclinationPercent = r.GetDouble(6), UncertaintyPercent = r.GetDouble(7), HorizontalDeg = ND(r[8]), UncertaintyHorizontalDeg = ND(r[9]),
                CutoffTiltDeg = ND(r[10]), SharpnessIndex = ND(r[11]), Outcome = S(r[12]), Summary = S(r[13]), Origin = S(r[14]), AnalysisJson = S(r[15]), ImagePath = S(r[16]),
            });
        return list;
    }

    // ---------------- Settings & audit ----------------
    public string? GetSetting(string key)
    {
        using var c = Open();
        using var cmd = Cmd(c, "SELECT value FROM settings WHERE key=$k", ("$k", key));
        return cmd.ExecuteScalar() as string;
    }

    public void SetSetting(string key, string value)
    {
        using var c = Open();
        using var cmd = Cmd(c, "INSERT OR REPLACE INTO settings(key,value) VALUES($k,$v)", ("$k", key), ("$v", value));
        cmd.ExecuteNonQuery();
    }

    public void Audit(string actor, string action, string detail)
    {
        using var c = Open();
        using var cmd = Cmd(c, "INSERT INTO audit_log(ts,actor,action,detail) VALUES($t,$a,$ac,$d)", ("$t", D(DateTimeOffset.Now)), ("$a", actor), ("$ac", action), ("$d", detail));
        cmd.ExecuteNonQuery();
    }

    public List<AuditEntry> AuditLog(int max = 200)
    {
        using var c = Open();
        using var cmd = Cmd(c, "SELECT id,ts,actor,action,detail FROM audit_log ORDER BY id DESC LIMIT $m", ("$m", max));
        using var r = cmd.ExecuteReader();
        var list = new List<AuditEntry>();
        while (r.Read()) list.Add(new AuditEntry { Id = r.GetInt64(0), Ts = PD(r[1]), Actor = S(r[2]), Action = S(r[3]), Detail = S(r[4]) });
        return list;
    }
}
