using Avr8Sharp.Tests.Utils;

namespace Avr8Sharp.Tests;

[TestFixture]
public class Cpu : AvrTestBase
{
	protected override ushort SramByteCount => 0x1000;

	[Test(Description = "The initial value of the stack pointer should be the lasr byte of internal SRAM")]
	public void Initial_Stack_Pointer_Value()
	{
		Assert.That(Cpu.Sp, Is.EqualTo(0x10FF));
	}
	
	[Test(Description = "SetProgramByte at an odd address replaces the high byte of its word, up to the last byte of flash")]
	public void SetProgramByte_OddAddress()
	{
		var cpu = new AVR8Sharp.Core.Cpu(new ushort[4]);
		cpu.SetProgramWord(1, 0x1234);
		cpu.SetProgramWord(3, 0x5678);
		cpu.SetProgramByte(3, 0xab);
		Assert.Multiple(() =>
		{
			Assert.That(cpu.ProgramMemory[1], Is.EqualTo(0xab34), "word 1 after writing byte 3");
			Assert.DoesNotThrow(() => cpu.SetProgramByte(7, 0xcd), "writing the last byte");
			Assert.That(cpu.ProgramMemory[3], Is.EqualTo(0xcd78), "word 3 after writing byte 7");
		});
	}
	
	[TestFixture]
	public class Events : AvrTestBase
	{
		protected override ushort SramByteCount => 0x1000;

#pragma warning disable CS0618 // these test the obsolete delegate methods
		[Test(Description = "The queued events should be executed after a given number of cycles")]
		public void Execute_Queued_Events ()
		{
			var events = new List<KeyValuePair<int, ulong>> ();
			int[] list = [1, 4, 10, ];
			for (int i = 0; i < list.Length; i++) {
				var value = list[i];
				Cpu.AddClockEvent (() => {
					events.Add (new KeyValuePair<int, ulong> (value, Cpu.Cycles));
				}, value);
			}
			for (var i = 0; i < 10; i++) {
				Cpu.Cycles++;
				Cpu.Tick ();
			}
			
			// Events length should be 3
			Assert.That(events, Has.Count.EqualTo(3));
            Assert.Multiple(() =>
            {
	            // events[0] should be (1, 1)
                Assert.That(events[0].Key, Is.EqualTo(1));
                Assert.That(events[0].Value, Is.EqualTo(1));
                // events[1] should be (4, 4)
                Assert.That(events[1].Key, Is.EqualTo(4));
                Assert.That(events[1].Value, Is.EqualTo(4));
                // events[2] should be (10, 10)
                Assert.That(events[2].Key, Is.EqualTo(10));
                Assert.That(events[2].Value, Is.EqualTo(10));
            });
        }

		[Test(Description = "The queued events should be correctly sorted when added in reverse order")]
		public void Order_Reversed_Events ()
		{
			var events = new List<KeyValuePair<int, ulong>> ();
			int[] list = [10, 4, 1, ];
			for (int i = 0; i < list.Length; i++) {
				var value = list[i];
				Cpu.AddClockEvent (() => {
					events.Add (new KeyValuePair<int, ulong> (value, Cpu.Cycles));
				}, value);
			}
			for (var i = 0; i < 10; i++) {
				Cpu.Cycles++;
				Cpu.Tick ();
			}
			
			// Events length should be 3
			Assert.That(events, Has.Count.EqualTo(3));
			Assert.Multiple(() =>
			{
	            // events[0] should be (1, 1)
				Assert.That(events[0].Key, Is.EqualTo(1));
				Assert.That(events[0].Value, Is.EqualTo(1));
				// events[1] should be (4, 4)
				Assert.That(events[1].Key, Is.EqualTo(4));
				Assert.That(events[1].Value, Is.EqualTo(4));
				// events[2] should be (10, 10)
				Assert.That(events[2].Key, Is.EqualTo(10));
				Assert.That(events[2].Value, Is.EqualTo(10));
			});
		}

#pragma warning restore CS0618
		[TestFixture]
		public class Handles : AvrTestBase
		{
			private void Run (int cycles)
			{
				for (var i = 0; i < cycles; i++) {
					Cpu.Cycles++;
					Cpu.Tick ();
				}
			}

			[Test(Description = "Occurrences run in due order, and those due on the same cycle in scheduling order")]
			public void Run_In_Due_Then_Scheduling_Order ()
			{
				var order = new List<string> ();
				Cpu.ScheduleClockEvent (() => order.Add ("b5"), 5);
				Cpu.ScheduleClockEvent (() => order.Add ("a3"), 3);
				Cpu.ScheduleClockEvent (() => order.Add ("c5"), 5);
				Cpu.ScheduleClockEvent (() => order.Add ("d1"), 0); // at least one cycle
				Cpu.ScheduleClockEvent (() => order.Add ("e5"), 5);
				Run (5);
				Assert.That (order, Is.EqualTo (new[] { "d1", "a3", "b5", "c5", "e5" }));
			}

			[Test(Description = "Cancelling one of two occurrences of the same delegate leaves the other")]
			public void Cancel_One_Of_Two_With_The_Same_Delegate ()
			{
				var firedAt = new List<ulong> ();
				Action callback = () => firedAt.Add (Cpu.Cycles);
				var first = Cpu.ScheduleClockEvent (callback, 2);
				var second = Cpu.ScheduleClockEvent (callback, 4);
				Assert.That (Cpu.CancelClockEvent (second), Is.True);
				Run (6);
				Assert.Multiple (() => {
					Assert.That (firedAt, Is.EqualTo (new ulong[] { 2 }));
					Assert.That (Cpu.IsClockEventPending (first), Is.False);
				});
			}

			[Test(Description = "A handle is pending until its occurrence starts running, and not inside its own callback")]
			public void Pending_Until_It_Runs ()
			{
				var pendingInside = true;
				var handle = default (AVR8Sharp.Core.ClockEventHandle);
				handle = Cpu.ScheduleClockEvent (() => pendingInside = Cpu.IsClockEventPending (handle), 3);
				Run (2);
				Assert.That (Cpu.IsClockEventPending (handle), Is.True, "before it is due");
				Run (1);
				Assert.Multiple (() => {
					Assert.That (pendingInside, Is.False, "inside its own callback");
					Assert.That (Cpu.IsClockEventPending (handle), Is.False, "after it ran");
					Assert.That (Cpu.CancelClockEvent (handle), Is.False, "cancelled after it ran");
				});
			}

			[Test(Description = "A cancelled occurrence is no longer pending and never runs")]
			public void Not_Pending_After_Cancel ()
			{
				var fired = 0;
				var handle = Cpu.ScheduleClockEvent (() => fired++, 3);
				Assert.Multiple (() => {
					Assert.That (Cpu.CancelClockEvent (handle), Is.True);
					Assert.That (Cpu.IsClockEventPending (handle), Is.False);
					Assert.That (Cpu.CancelClockEvent (handle), Is.False, "cancelled twice");
				});
				Run (5);
				Assert.That (fired, Is.Zero);
			}

			[Test(Description = "A CPU reset leaves no handle pending, and an old handle does not name what is scheduled after it")]
			public void Not_Pending_After_Reset ()
			{
				var fired = new List<string> ();
				var before = Cpu.ScheduleClockEvent (() => fired.Add ("before"), 3);
				Cpu.Reset ();
				Assert.That (Cpu.IsClockEventPending (before), Is.False, "after the reset");

				var after = Cpu.ScheduleClockEvent (() => fired.Add ("after"), 3);
				Assert.Multiple (() => {
					Assert.That (Cpu.IsClockEventPending (before), Is.False, "once another occurrence is scheduled");
					Assert.That (Cpu.CancelClockEvent (before), Is.False);
					Assert.That (Cpu.IsClockEventPending (after), Is.True);
				});
				Run (3);
				Assert.That (fired, Is.EqualTo (new[] { "after" }));
			}

			[Test(Description = "The default handle is never pending, and cancelling it does nothing")]
			public void Default_Handle_Names_None ()
			{
				var fired = 0;
				Cpu.ScheduleClockEvent (() => fired++, 1);
				Assert.Multiple (() => {
					Assert.That (Cpu.IsClockEventPending (default), Is.False);
					Assert.That (Cpu.CancelClockEvent (default), Is.False);
				});
				Run (1);
				Assert.That (fired, Is.EqualTo (1));
			}

			[Test(Description = "A stale handle does not cancel a later occurrence of the same delegate")]
			public void Stale_Handle_Leaves_Later_Occurrence ()
			{
				var fired = 0;
				Action callback = () => fired++;
				var stale = Cpu.ScheduleClockEvent (callback, 2);
				Assert.That (Cpu.CancelClockEvent (stale), Is.True);
				var ran = Cpu.ScheduleClockEvent (callback, 1);
				Run (1);
				var later = Cpu.ScheduleClockEvent (callback, 2);
				Assert.Multiple (() => {
					Assert.That (Cpu.CancelClockEvent (stale), Is.False);
					Assert.That (Cpu.CancelClockEvent (ran), Is.False);
					Assert.That (Cpu.IsClockEventPending (later), Is.True);
					Assert.That (later, Is.Not.EqualTo (stale));
				});
				Run (2);
				Assert.That (fired, Is.EqualTo (2));
			}

#pragma warning disable CS0618 // the obsolete methods share the queue
			[Test(Description = "The obsolete methods and the handles share one queue and its order")]
			public void Obsolete_And_Handle_Methods_Share_The_Queue ()
			{
				var order = new List<string> ();
				Action old = () => order.Add ("old");
				Cpu.ScheduleClockEvent (() => order.Add ("new1"), 2);
				Cpu.AddClockEvent (old, 2);
				var cancelled = Cpu.ScheduleClockEvent (() => order.Add ("cancelled"), 2);
				Cpu.ScheduleClockEvent (() => order.Add ("new2"), 2);
				Cpu.UpdateClockEvent (old, 2); // moves behind new2
				Assert.That (Cpu.CancelClockEvent (cancelled), Is.True);
				Cpu.AddClockEvent (() => order.Add ("first"), 1);
				Run (2);
				Assert.That (order, Is.EqualTo (new[] { "first", "new1", "new2", "old" }));
			}
#pragma warning restore CS0618

			[Test(Description = "A callback can schedule the next occurrence, as the timers do")]
			public void Schedule_From_A_Callback ()
			{
				var firedAt = new List<ulong> ();
				var handle = default (AVR8Sharp.Core.ClockEventHandle);
				Action callback = null!;
				callback = () => {
					firedAt.Add (Cpu.Cycles);
					if (firedAt.Count < 3) handle = Cpu.ScheduleClockEvent (callback, 4);
				};
				handle = Cpu.ScheduleClockEvent (callback, 4);
				Run (11);
				Assert.That (Cpu.IsClockEventPending (handle), Is.True, "the third occurrence");
				Run (1);
				Assert.Multiple (() => {
					Assert.That (firedAt, Is.EqualTo (new ulong[] { 4, 8, 12 }));
					Assert.That (Cpu.IsClockEventPending (handle), Is.False);
				});
			}
		}

#pragma warning disable CS0618 // these test the obsolete delegate methods
		[TestFixture]
		class UpdateClockEvent : AvrTestBase
		{
			protected override ushort SramByteCount => 0x1000;

			[Test(Description = "The cycles count should be updated according to the number of cycles of the given clock event")]
			public void Update_Cycles_Count_Based_On_Clock_Event ()
			{
				var events = new List<KeyValuePair<int, ulong>> ();
				var callbacks = new Dictionary<int, Action> ();
				int[] list = [10, 4, 1, ];
				for (int i = 0; i < list.Length; i++) {
					var value = list[i];
					callbacks[value] = Cpu.AddClockEvent (() => {
						events.Add (new KeyValuePair<int, ulong> (value, Cpu.Cycles));
					}, value);
				}
				Cpu.UpdateClockEvent (callbacks[4], 2);
				Cpu.UpdateClockEvent (callbacks[1], 12);
				for (int i = 0; i < 14; i++) {
					Cpu.Cycles++;
					Cpu.Tick ();
				}
				
				// Events length should be 3
				Assert.That(events, Has.Count.EqualTo(3));
				Assert.Multiple(() =>
				{
					// events[0] should be (1, 1)
					Assert.That(events[0].Key, Is.EqualTo(4));
					Assert.That(events[0].Value, Is.EqualTo(2));
					// events[1] should be (4, 4)
					Assert.That(events[1].Key, Is.EqualTo(10));
					Assert.That(events[1].Value, Is.EqualTo(10));
					// events[2] should be (10, 10)
					Assert.That(events[2].Key, Is.EqualTo(1));
					Assert.That(events[2].Value, Is.EqualTo(12));
				});
			}

			[TestFixture]
			class ClearClockEvent : AvrTestBase
			{
				protected override ushort SramByteCount => 0x1000;

				[Test(Description = "The clock event should be removed from the queue")]
				public void Remove_Clock_Event ()
				{
					var events = new List<KeyValuePair<int, ulong>> ();
					var callbacks = new Dictionary<int, Action> ();
					int[] list = [1, 4, 10, ];
					foreach (var value in list) {
						var value1 = value;
						callbacks[value] = Cpu.AddClockEvent (() => {
							events.Add (new KeyValuePair<int, ulong> (value1, Cpu.Cycles));
						}, value);
					}
					Cpu.ClearClockEvent (callbacks[4]);
					for (var i = 0; i < 10; i++) {
						Cpu.Cycles++;
						Cpu.Tick ();
					}
					
					// Events length should be 1
					Assert.That(events, Has.Count.EqualTo(2));
					Assert.Multiple(() =>
					{
						// events[0] should be (1, 1)
						Assert.That(events[0].Key, Is.EqualTo(1));
						Assert.That(events[0].Value, Is.EqualTo(1));
						
						// events[1] should be (10, 10)
						Assert.That(events[1].Key, Is.EqualTo(10));
						Assert.That(events[1].Value, Is.EqualTo(10));
					});
				}

				[Test (Description = "The method should return false if the clock event is not scheduled")]
				public void Not_Scheduled_Event ()
				{
					var event4 = Cpu.AddClockEvent (() => { }, 4);
					var event10 = Cpu.AddClockEvent (() => { }, 10);
					Cpu.AddClockEvent (() => { }, 1);
                    Assert.Multiple(() =>
                    {
                        // Both events should be successfully removed
                        Assert.That(Cpu.ClearClockEvent(event4), Is.True);
                        Assert.That(Cpu.ClearClockEvent(event10), Is.True);
                    });

                    Assert.Multiple(() =>
                    {
                        // And now we should get false, as the events have already been removed
                        Assert.That(Cpu.ClearClockEvent(event4), Is.False);
                        Assert.That(Cpu.ClearClockEvent(event10), Is.False);
                    });
                }
			}
		}
#pragma warning restore CS0618
	}
}
