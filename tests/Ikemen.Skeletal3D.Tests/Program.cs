using Ikemen.Core.Animation;
using Ikemen.Skeletal3D;

var action = new SkeletalClipMap("Strike", 0, 0.125, 0.75, 1);
var element = new AirElement(0, 0, 0, 0, 5, false, false, [], [], "motion.air", 2);
var sample = new AirFrameSample(1, 2, 7, -5, false, element);
if (action.SecondsAt(sample, 8) != 3)
    throw new Exception("Expected the third tick in a five-tick element to sample 3 seconds into the eight-second clip");

var held = sample with { Element = element with { Duration = -1 }, ElementTime = 950 };
if (action.SecondsAt(held, 8) != 1)
    throw new Exception("A held AIR element must retain its authored time");
Console.WriteLine("PASS AIR element boundaries and held frames map to their authored clip times");
