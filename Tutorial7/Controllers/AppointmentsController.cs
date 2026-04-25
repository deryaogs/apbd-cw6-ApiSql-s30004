using Microsoft.AspNetCore.Mvc;
using Tutorial7.DTOs;
using Tutorial7.Services;

namespace Tutorial7.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class AppointmentsController : ControllerBase
    {
        private readonly IAppointmentsService _appointmentsService;

        public AppointmentsController(IAppointmentsService appointmentsService)
        {
            _appointmentsService = appointmentsService;
        }

        [HttpGet]
        public async Task<IActionResult> Get([FromQuery] string? status, [FromQuery] string? patientLastName)
        {
            var appointments = await _appointmentsService.GetAllAppointmentsAsync(status, patientLastName);
            return Ok(appointments);
        }

        [HttpGet("{idAppointment:int}")]
        public async Task<IActionResult> GetById(int idAppointment)
        {
            var appointment = await _appointmentsService.GetAppointmentByIdAsync(idAppointment);
            if (appointment == null)
                return NotFound(new ErrorResponseDto { Message = "Appointment not found." });

            return Ok(appointment);
        }

        [HttpPost]
        public async Task<IActionResult> Create([FromBody] CreateAppointmentRequestDto dto)
        {
            try
            {
                var id = await _appointmentsService.CreateAppointmentAsync(dto);
                return Created($"/api/appointments/{id}", new { IdAppointment = id });
            }
            catch (InvalidOperationException ex)
            {
                if (ex.Message.Contains("already has a scheduled appointment"))
                    return Conflict(new ErrorResponseDto { Message = ex.Message });

                return BadRequest(new ErrorResponseDto { Message = ex.Message });
            }
        }

        [HttpPut("{idAppointment:int}")]
        public async Task<IActionResult> Update(int idAppointment, [FromBody] UpdateAppointmentRequestDto dto)
        {
            try
            {
                var updated = await _appointmentsService.UpdateAppointmentAsync(idAppointment, dto);
                if (!updated)
                    return NotFound(new ErrorResponseDto { Message = "Appointment not found." });

                return Ok();
            }
            catch (InvalidOperationException ex)
            {
                if (ex.Message.Contains("already has a scheduled appointment"))
                    return Conflict(new ErrorResponseDto { Message = ex.Message });

                return BadRequest(new ErrorResponseDto { Message = ex.Message });
            }
        }

        [HttpDelete("{idAppointment:int}")]
        public async Task<IActionResult> Delete(int idAppointment)
        {
            try
            {
                var deleted = await _appointmentsService.DeleteAppointmentAsync(idAppointment);
                if (!deleted)
                    return NotFound(new ErrorResponseDto { Message = "Appointment not found." });

                return NoContent();
            }
            catch (InvalidOperationException ex)
            {
                return Conflict(new ErrorResponseDto { Message = ex.Message });
            }
        }
    }
}
