using System.Data;
using Microsoft.Data.SqlClient;
using Tutorial7.DTOs;

namespace Tutorial7.Services;

public class AppointmentsService : IAppointmentsService
{
    private readonly string _connectionString;

    public AppointmentsService(IConfiguration configuration)
    {
        _connectionString = configuration.GetConnectionString("DefaultConnection")!;
    }

    public async Task<IEnumerable<AppointmentListDto>> GetAllAppointmentsAsync(string? status, string? patientLastName)
    {
        const string query = """
            SELECT
                a.IdAppointment,
                a.AppointmentDate,
                a.Status,
                a.Reason,
                p.FirstName + N' ' + p.LastName AS PatientFullName,
                p.Email AS PatientEmail
            FROM dbo.Appointments a
            JOIN dbo.Patients p ON p.IdPatient = a.IdPatient
            WHERE (@Status IS NULL OR a.Status = @Status)
              AND (@PatientLastName IS NULL OR p.LastName = @PatientLastName)
            ORDER BY a.AppointmentDate;
            """;

        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();

        await using var command = new SqlCommand(query, connection);
        command.Parameters.Add("@Status", SqlDbType.NVarChar, 30).Value =
            (object?)status ?? DBNull.Value;
        command.Parameters.Add("@PatientLastName", SqlDbType.NVarChar, 80).Value =
            (object?)patientLastName ?? DBNull.Value;

        await using var reader = await command.ExecuteReaderAsync();

        var appointments = new List<AppointmentListDto>();
        while (await reader.ReadAsync())
        {
            appointments.Add(new AppointmentListDto
            {
                IdAppointment = reader.GetInt32(0),
                AppointmentDate = reader.GetDateTime(1),
                Status = reader.GetString(2),
                Reason = reader.GetString(3),
                PatientFullName = reader.GetString(4),
                PatientEmail = reader.GetString(5)
            });
        }

        return appointments;
    }

    public async Task<AppointmentDetailsDto?> GetAppointmentByIdAsync(int idAppointment)
    {
        const string query = """
            SELECT
                a.IdAppointment,
                a.AppointmentDate,
                a.Status,
                a.Reason,
                a.InternalNotes,
                a.CreatedAt,
                p.FirstName + N' ' + p.LastName AS PatientFullName,
                p.Email AS PatientEmail,
                p.PhoneNumber AS PatientPhoneNumber,
                d.FirstName + N' ' + d.LastName AS DoctorFullName,
                d.LicenseNumber AS DoctorLicenseNumber,
                s.Name AS SpecializationName
            FROM dbo.Appointments a
            JOIN dbo.Patients p ON p.IdPatient = a.IdPatient
            JOIN dbo.Doctors d ON d.IdDoctor = a.IdDoctor
            JOIN dbo.Specializations s ON s.IdSpecialization = d.IdSpecialization
            WHERE a.IdAppointment = @IdAppointment;
            """;

        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();

        await using var command = new SqlCommand(query, connection);
        command.Parameters.Add("@IdAppointment", SqlDbType.Int).Value = idAppointment;

        await using var reader = await command.ExecuteReaderAsync();

        if (!await reader.ReadAsync())
            return null;

        return new AppointmentDetailsDto
        {
            IdAppointment = reader.GetInt32(0),
            AppointmentDate = reader.GetDateTime(1),
            Status = reader.GetString(2),
            Reason = reader.GetString(3),
            InternalNotes = reader.IsDBNull(4) ? null : reader.GetString(4),
            CreatedAt = reader.GetDateTime(5),
            PatientFullName = reader.GetString(6),
            PatientEmail = reader.GetString(7),
            PatientPhoneNumber = reader.GetString(8),
            DoctorFullName = reader.GetString(9),
            DoctorLicenseNumber = reader.GetString(10),
            SpecializationName = reader.GetString(11)
        };
    }

    public async Task<int> CreateAppointmentAsync(CreateAppointmentRequestDto dto)
    {
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();

        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync();

        try
        {
            // Validate patient exists and is active
            const string patientQuery = """
                SELECT COUNT(1) FROM dbo.Patients
                WHERE IdPatient = @IdPatient AND IsActive = 1;
                """;
            await using (var patientCmd = new SqlCommand(patientQuery, connection, transaction))
            {
                patientCmd.Parameters.Add("@IdPatient", SqlDbType.Int).Value = dto.IdPatient;
                var patientCount = Convert.ToInt32(await patientCmd.ExecuteScalarAsync());
                if (patientCount == 0)
                    throw new InvalidOperationException("Patient does not exist or is not active.");
            }

            // Validate doctor exists and is active
            const string doctorQuery = """
                SELECT COUNT(1) FROM dbo.Doctors
                WHERE IdDoctor = @IdDoctor AND IsActive = 1;
                """;
            await using (var doctorCmd = new SqlCommand(doctorQuery, connection, transaction))
            {
                doctorCmd.Parameters.Add("@IdDoctor", SqlDbType.Int).Value = dto.IdDoctor;
                var doctorCount = Convert.ToInt32(await doctorCmd.ExecuteScalarAsync());
                if (doctorCount == 0)
                    throw new InvalidOperationException("Doctor does not exist or is not active.");
            }

            // Check appointment date is not in the past
            if (dto.AppointmentDate < DateTime.Now)
                throw new InvalidOperationException("Appointment date cannot be in the past.");

            // Check reason
            if (string.IsNullOrWhiteSpace(dto.Reason) || dto.Reason.Length > 250)
                throw new InvalidOperationException("Reason cannot be empty and must be at most 250 characters.");

            // Check doctor conflict at exactly the same time
            const string conflictQuery = """
                SELECT COUNT(1) FROM dbo.Appointments
                WHERE IdDoctor = @IdDoctor
                  AND AppointmentDate = @AppointmentDate
                  AND Status = N'Scheduled';
                """;
            await using (var conflictCmd = new SqlCommand(conflictQuery, connection, transaction))
            {
                conflictCmd.Parameters.Add("@IdDoctor", SqlDbType.Int).Value = dto.IdDoctor;
                conflictCmd.Parameters.Add("@AppointmentDate", SqlDbType.DateTime2).Value = dto.AppointmentDate;
                var conflictCount = Convert.ToInt32(await conflictCmd.ExecuteScalarAsync());
                if (conflictCount > 0)
                    throw new InvalidOperationException("Doctor already has a scheduled appointment at exactly the same time.");
            }

            // Insert appointment
            const string insertQuery = """
                INSERT INTO dbo.Appointments (IdPatient, IdDoctor, AppointmentDate, Status, Reason)
                VALUES (@IdPatient, @IdDoctor, @AppointmentDate, N'Scheduled', @Reason);
                SELECT CAST(SCOPE_IDENTITY() AS INT);
                """;
            await using (var insertCmd = new SqlCommand(insertQuery, connection, transaction))
            {
                insertCmd.Parameters.Add("@IdPatient", SqlDbType.Int).Value = dto.IdPatient;
                insertCmd.Parameters.Add("@IdDoctor", SqlDbType.Int).Value = dto.IdDoctor;
                insertCmd.Parameters.Add("@AppointmentDate", SqlDbType.DateTime2).Value = dto.AppointmentDate;
                insertCmd.Parameters.Add("@Reason", SqlDbType.NVarChar, 250).Value = dto.Reason;

                var id = Convert.ToInt32(await insertCmd.ExecuteScalarAsync());
                await transaction.CommitAsync();
                return id;
            }
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }
    }

    public async Task<bool> UpdateAppointmentAsync(int idAppointment, UpdateAppointmentRequestDto dto)
    {
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();

        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync();

        try
        {
            // Check appointment exists and get current status and date
            const string existsQuery = """
                SELECT Status, AppointmentDate FROM dbo.Appointments
                WHERE IdAppointment = @IdAppointment;
                """;
            string? currentStatus = null;
            DateTime? currentDate = null;

            await using (var existsCmd = new SqlCommand(existsQuery, connection, transaction))
            {
                existsCmd.Parameters.Add("@IdAppointment", SqlDbType.Int).Value = idAppointment;
                await using var reader = await existsCmd.ExecuteReaderAsync();
                if (!await reader.ReadAsync())
                    return false;

                currentStatus = reader.GetString(0);
                currentDate = reader.GetDateTime(1);
            }

            // Validate patient exists and is active
            const string patientQuery = """
                SELECT COUNT(1) FROM dbo.Patients
                WHERE IdPatient = @IdPatient AND IsActive = 1;
                """;
            await using (var patientCmd = new SqlCommand(patientQuery, connection, transaction))
            {
                patientCmd.Parameters.Add("@IdPatient", SqlDbType.Int).Value = dto.IdPatient;
                var patientCount = Convert.ToInt32(await patientCmd.ExecuteScalarAsync());
                if (patientCount == 0)
                    throw new InvalidOperationException("Patient does not exist or is not active.");
            }

            // Validate doctor exists and is active
            const string doctorQuery = """
                SELECT COUNT(1) FROM dbo.Doctors
                WHERE IdDoctor = @IdDoctor AND IsActive = 1;
                """;
            await using (var doctorCmd = new SqlCommand(doctorQuery, connection, transaction))
            {
                doctorCmd.Parameters.Add("@IdDoctor", SqlDbType.Int).Value = dto.IdDoctor;
                var doctorCount = Convert.ToInt32(await doctorCmd.ExecuteScalarAsync());
                if (doctorCount == 0)
                    throw new InvalidOperationException("Doctor does not exist or is not active.");
            }

            // Validate status
            var validStatuses = new[] { "Scheduled", "Completed", "Cancelled" };
            if (!validStatuses.Contains(dto.Status))
                throw new InvalidOperationException("Status must be one of: Scheduled, Completed, Cancelled.");

            // If appointment is already Completed, do not allow changing its date
            if (currentStatus == "Completed" && dto.AppointmentDate != currentDate)
                throw new InvalidOperationException("Cannot change the date of a completed appointment.");

            // When changing the date, check conflicts with other appointments of the same doctor
            if (dto.AppointmentDate != currentDate)
            {
                const string conflictQuery = """
                    SELECT COUNT(1) FROM dbo.Appointments
                    WHERE IdDoctor = @IdDoctor
                      AND AppointmentDate = @AppointmentDate
                      AND Status = N'Scheduled'
                      AND IdAppointment <> @IdAppointment;
                    """;
                await using (var conflictCmd = new SqlCommand(conflictQuery, connection, transaction))
                {
                    conflictCmd.Parameters.Add("@IdDoctor", SqlDbType.Int).Value = dto.IdDoctor;
                    conflictCmd.Parameters.Add("@AppointmentDate", SqlDbType.DateTime2).Value = dto.AppointmentDate;
                    conflictCmd.Parameters.Add("@IdAppointment", SqlDbType.Int).Value = idAppointment;
                    var conflictCount = Convert.ToInt32(await conflictCmd.ExecuteScalarAsync());
                    if (conflictCount > 0)
                        throw new InvalidOperationException("Doctor already has a scheduled appointment at exactly the same time.");
                }
            }

            // Update appointment
            const string updateQuery = """
                UPDATE dbo.Appointments
                SET IdPatient = @IdPatient,
                    IdDoctor = @IdDoctor,
                    AppointmentDate = @AppointmentDate,
                    Status = @Status,
                    Reason = @Reason,
                    InternalNotes = @InternalNotes
                WHERE IdAppointment = @IdAppointment;
                """;
            await using (var updateCmd = new SqlCommand(updateQuery, connection, transaction))
            {
                updateCmd.Parameters.Add("@IdPatient", SqlDbType.Int).Value = dto.IdPatient;
                updateCmd.Parameters.Add("@IdDoctor", SqlDbType.Int).Value = dto.IdDoctor;
                updateCmd.Parameters.Add("@AppointmentDate", SqlDbType.DateTime2).Value = dto.AppointmentDate;
                updateCmd.Parameters.Add("@Status", SqlDbType.NVarChar, 30).Value = dto.Status;
                updateCmd.Parameters.Add("@Reason", SqlDbType.NVarChar, 250).Value = dto.Reason;
                updateCmd.Parameters.Add("@InternalNotes", SqlDbType.NVarChar, 500).Value =
                    (object?)dto.InternalNotes ?? DBNull.Value;
                updateCmd.Parameters.Add("@IdAppointment", SqlDbType.Int).Value = idAppointment;

                await updateCmd.ExecuteNonQueryAsync();
            }

            await transaction.CommitAsync();
            return true;
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }
    }

    public async Task<bool> DeleteAppointmentAsync(int idAppointment)
    {
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();

        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync();

        try
        {
            // Check appointment exists and get status
            const string statusQuery = """
                SELECT Status FROM dbo.Appointments
                WHERE IdAppointment = @IdAppointment;
                """;
            string? status = null;
            await using (var statusCmd = new SqlCommand(statusQuery, connection, transaction))
            {
                statusCmd.Parameters.Add("@IdAppointment", SqlDbType.Int).Value = idAppointment;
                var result = await statusCmd.ExecuteScalarAsync();
                if (result == null || result == DBNull.Value)
                    return false;

                status = (string)result;
            }

            if (status == "Completed")
                throw new InvalidOperationException("Cannot delete a completed appointment.");

            const string deleteQuery = """
                DELETE FROM dbo.Appointments
                WHERE IdAppointment = @IdAppointment;
                """;
            await using (var deleteCmd = new SqlCommand(deleteQuery, connection, transaction))
            {
                deleteCmd.Parameters.Add("@IdAppointment", SqlDbType.Int).Value = idAppointment;
                await deleteCmd.ExecuteNonQueryAsync();
            }

            await transaction.CommitAsync();
            return true;
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }
    }
}
