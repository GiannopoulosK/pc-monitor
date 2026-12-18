using PcMonitor.Core.Hardware;

namespace PcMonitor.Core.Tests.Llm;

// Canned hardware shared by the live Gemma call and the test that parses its saved reply.
static class LiveFans
{
    public static readonly FanChannel[] Fans =
    {
        new("cpu_fan", "CPU Fan", FanKind.Motherboard, true),
        new("aio_pump", "AIO_PUMP", FanKind.Motherboard, true),
        new("case_fan", "Chassis Fan", FanKind.Motherboard, true),
        new("gpu0", "GPU Fan", FanKind.Gpu, true),
    };
}
